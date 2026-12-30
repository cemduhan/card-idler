using CardIdler.Core;
using CardIdler.Steam;
using Microsoft.Web.WebView2.WinForms;

namespace CardIdler;

public sealed class MainForm : Form
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardIdler");
    private static readonly string PreferencesPath = Path.Combine(DataFolder, "settings.json");

    private readonly IdleQueue queue = new();
    private readonly IdleRunner runner = new();
    private readonly Preferences preferences = Preferences.Load(PreferencesPath);
    private readonly DropHistory history = new(DataFolder);
    private readonly CommunityBrowser browser;
    private readonly TrayIcon tray;

    private readonly WebView2 view = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly RowListView list = new() { Dock = DockStyle.Fill };
    private readonly ContextMenuStrip rowMenu = new();
    private readonly Button accountButton = MakeButton("Sign in");
    private readonly Button refreshButton = MakeButton("Refresh");
    private readonly Button startButton = MakeButton("Start");
    private readonly Button skipButton = MakeButton("Skip");
    private readonly Button nowButton = MakeButton("Idle now");
    private readonly Button topButton = MakeButton("Idle next");
    private readonly Button upButton = MakeButton("Move up");
    private readonly Button downButton = MakeButton("Move down");
    private readonly Button excludeButton = MakeButton("Exclude");
    private readonly Button settingsButton = MakeButton("Settings");
    private readonly TextBox searchBox = new() { Width = 260, PlaceholderText = "Search games (Ctrl+F)", AccessibleName = "Search games" };
    private readonly ComboBox orderBox = new() { Width = 160, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Order" };
    private readonly Label searchCount = new() { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
    private readonly FlowLayoutPanel filterBar = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 6) };
    private readonly StatsBar statsBar = new();
    private readonly GameIcons icons = new();
    private readonly NowPanel nowPanel;
    private readonly Label status = new()
    {
        Dock = DockStyle.Bottom, AutoSize = false, Height = 36, Padding = new Padding(10, 0, 10, 0),
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false,
    };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };

    private ulong? account;
    private bool signingIn;
    private bool busy = true;
    private bool exiting;
    private bool scrollToSelection;
    private bool startedUp;
    private bool carryOn; // idling should resume once the games have loaded, because Windows started the app
    private bool loaded;
    private DateTime? connectAt; // when to try loading the games again after a failed start
    private int connectFailures;
    private bool sessionExpired; // Steam's website signed us out; idling can carry on meanwhile
    private DateTime lastCheckAlert;

    // While Steam is unavailable the queue stays Running and starting is retried.
    private DateTime? retryAt;
    private DateTime? outageStart;
    private bool outageNotified;
    private int startFailures;
    private int? steamProcessId;
    private DateTime nextCheck;
    private Func<string> countdownText; // builds the status text that shows the time left
    private string countdownShown;
    private DateTime lastTick;
    private string pausedForGame; // name of the real game that idling is waiting for
    private int quietTicks;
    private readonly HashSet<uint> playAnyway = []; // games the user chose to keep idling alongside

    public MainForm()
    {
        Text = "Card Idler " + Application.ProductVersion.Split('+')[0]; // drop the commit id
        Icon = TrayIcon.CreateImage();
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1010, 620);
        MinimumSize = new Size(560, 400);
        StartPosition = FormStartPosition.CenterScreen;

        list.AddColumn("Game", 180, 0.55);
        list.AddColumn("Drops left", 90, 0.12, HorizontalAlignment.Right);
        list.AddColumn("Hours", 80, 0.12, HorizontalAlignment.Right);
        list.AddColumn("Status", 170, 0.21);
        list.ContextMenuStrip = rowMenu;
        list.SmallImageList = icons.Images;
        HandleCreated += (_, _) => icons.SetDpi(DeviceDpi);
        DpiChanged += (_, e) => { icons.SetDpi(e.DeviceDpiNew); UpdateList(); };

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        toolbar.Controls.AddRange([startButton, skipButton, nowButton, topButton, upButton, downButton, excludeButton, refreshButton, settingsButton, accountButton]);
        orderBox.Items.AddRange(["My order", "Fewest drops first", "Most hours first"]); // same order as GameOrder
        orderBox.SelectedIndex = (int)preferences.Sort;
        var orderLabel = new Label { Text = "Order:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, 0, 0) };
        filterBar.Controls.AddRange([orderLabel, orderBox, searchBox, searchCount]);
        nowPanel = new NowPanel(icons);
        Controls.AddRange([list, view, filterBar, nowPanel, toolbar, statsBar, status]);

        browser = new CommunityBrowser(view);
        tray = new TrayIcon(Icon, ShowFromTray,
            async () => await RunAsync(StartOrPauseAsync), async () => await RunAsync(SkipAsync), ExitApp);

        startButton.Click += async (_, _) => await RunAsync(StartOrPauseAsync);
        skipButton.Click += async (_, _) => await RunAsync(SkipAsync);
        nowButton.Click += async (_, _) => await RunAsync(IdleNowAsync);
        topButton.Click += (_, _) => ReorderSelected(queue.MoveToTop);
        upButton.Click += (_, _) => ReorderSelected(games => queue.Move(games, -1));
        downButton.Click += (_, _) => ReorderSelected(games => queue.Move(games, 1));
        excludeButton.Click += async (_, _) => await RunAsync(() => ChangeExcludedAsync(GetExcludeAction(SelectedGames)));
        refreshButton.Click += async (_, _) => await RunAsync(LoadGamesAsync);
        settingsButton.Click += async (_, _) => await ChangeSettingsAsync();
        accountButton.Click += async (_, _) => await RunAsync(AccountClickedAsync);
        orderBox.SelectionChangeCommitted += async (_, _) => await RunWhenFreeAsync(ChangeOrderAsync);
        searchBox.TextChanged += (_, _) => { UpdateList(); UpdateButtons(); };
        view.NavigationCompleted += async (_, _) => await OnSignInPageLoadedAsync();
        list.SelectionChanged += UpdateButtons;
        rowMenu.Opening += OnRowMenuOpening;
        timer.Tick += async (_, _) => await OnTickAsync();

        Shown += async (_, _) => await StartUpAsync();
        FormClosing += OnFormClosing;
        FormClosed += (_, _) => { timer.Stop(); UpdateHistory(history.Save); runner.Dispose(); tray.Dispose(); icons.Dispose(); SleepBlocker.Set(false); };
        UpdateUi();
    }

    /// <summary>Set before showing the window: it stays in the tray at first and carries on idling.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool StartInTray { get; set; }

    protected override void SetVisibleCore(bool value)
    {
        if (value && StartInTray)
        {
            StartInTray = false; // the next time, the user is opening it
            carryOn = true;
            if (!IsHandleCreated) CreateHandle();
            BeginInvoke(async () => await StartUpAsync());
            value = false;
        }
        base.SetVisibleCore(value);
    }

    private async Task StartUpAsync()
    {
        if (startedUp) return;
        startedUp = true;
        busy = false;
        await RunAsync(InitializeAsync);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F) && filterBar.Visible)
        {
            searchBox.Focus();
            searchBox.SelectAll();
            return true;
        }
        if (keyData == Keys.Escape && searchBox.Focused && searchBox.TextLength > 0)
        {
            searchBox.Clear();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>The selected games, in list order.</summary>
    private List<CardGame> SelectedGames
    {
        get
        {
            HashSet<uint> ids = SelectedIds;
            return queue.Games.Where(g => ids.Contains(g.AppId)).ToList();
        }
    }

    private HashSet<uint> SelectedIds => list.SelectedItems.Cast<ListViewItem>().Select(i => (uint)i.Tag).ToHashSet();

    private static Button MakeButton(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(90, 32) };

    public void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    public void ExitApp()
    {
        exiting = true;
        Close();
    }

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        // Only the X button hides the window. Exit and Windows shutdown really close it.
        if (exiting || e.CloseReason != CloseReason.UserClosing) return;
        e.Cancel = true;
        Hide();
        if (preferences.TrayNoticeShown) return;
        tray.Notify("Card Idler is still running", "Double-click its tray icon to open it. Right-click it to exit.");
        preferences.TrayNoticeShown = true;
        SavePreferences();
    }

    /// <summary>Runs one action at a time and shows any failure in the status bar.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        UpdateUi();
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                status.Text = ex.Message;
                if (!Visible || WindowState == FormWindowState.Minimized)
                    tray.Notify("Card Idler needs attention", ex.Message, ToolTipIcon.Warning);
            }
        }
        finally
        {
            busy = false;
            if (!IsDisposed) UpdateUi();
        }
    }

    /// <summary>Like RunAsync, but waits for the current action instead of giving up.</summary>
    private async Task RunWhenFreeAsync(Func<Task> action)
    {
        while (busy && !IsDisposed) await Task.Delay(100);
        if (!IsDisposed) await RunAsync(action);
    }

    private void SavePreferences()
    {
        try
        {
            preferences.Save(PreferencesPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = "Your order and excludes could not be saved: " + ex.Message;
        }
    }

    private async Task InitializeAsync()
    {
        status.Text = "Starting...";
        await browser.InitializeAsync();
        timer.Start();
        await ConnectAsync();
    }

    /// <summary>Loads the games at the start. Keeps trying, because Windows may start the app before the internet works.</summary>
    private async Task ConnectAsync()
    {
        try
        {
            connectAt = null;
            account = await browser.GetSignedInSteamIdAsync();
            if (account != null)
            {
                await LoadGamesAsync();
                return;
            }
            status.Text = "Sign in to Steam to see your card drops.";
            if (carryOn && preferences.WasIdling)
                tray.Notify("Sign in to Steam", "Open Card Idler and sign in to carry on idling.", ToolTipIcon.Warning);
        }
        catch (InvalidOperationException ex) when (!loaded && ex is not SignedOutException)
        {
            connectAt = DateTime.Now.AddMinutes(1);
            ShowCountdown(() => $"{ex.Message} Trying again in {TimeUntil(connectAt)}.");
            if (++connectFailures == 5 && !Visible) tray.Notify("Card Idler can't load your games yet", ex.Message + " It keeps trying.", ToolTipIcon.Warning);
        }
    }

    private async Task AccountClickedAsync()
    {
        connectAt = null;
        if (signingIn)
        {
            signingIn = false;
            status.Text = "Sign-in cancelled.";
        }
        else if (account != null && !sessionExpired)
        {
            StopIdling();
            queue.Clear();
            browser.SignOut();
            UpdateHistory(history.ForgetAll);
            account = null;
            status.Text = "Signed out.";
        }
        else
        {
            signingIn = true;
            status.Text = "Sign in on Steam's page above.";
            browser.ShowSignIn();
        }
        await Task.CompletedTask;
    }

    private async Task OnSignInPageLoadedAsync()
    {
        if (!signingIn) return;
        status.Text = "Sign in on Steam's page: " + view.Source.Host;
        // Idling carries on meanwhile, so a page can finish loading while something else is running.
        await RunWhenFreeAsync(async () =>
        {
            if (!signingIn) return;
            ulong? id = BadgeParser.GetSignedInSteamId(await browser.ReadCurrentPageAsync());
            if (id == null) return;
            if (account != null && account != id)
            {
                StopIdling();
                queue.Clear();
            }
            if (account != id) UpdateHistory(history.ForgetAll); // possibly someone else's games
            account = id;
            signingIn = false;
            UpdateUi();
            await LoadGamesAsync();
        });
    }

    private async Task LoadGamesAsync()
    {
        List<CardGame> games;
        try
        {
            games = await browser.GetGamesAsync(new Progress<string>(text => { if (busy) status.Text = text; }));
        }
        catch (SignedOutException)
        {
            sessionExpired = true;
            throw;
        }
        // Only touch the list once the new one has loaded completely.
        sessionExpired = false;
        uint? watched = queue.State == QueueState.Running && retryAt == null ? queue.Current?.AppId : null;
        queue.Update(games, preferences);
        connectAt = null;
        if (carryOn) CarryOn();
        loaded = true;
        UpdateHistory(() =>
        {
            foreach (CardGame game in games) history.Update(game.AppId, game.Name, game.DropsRemaining, game.AppId == watched, DateTimeOffset.Now);
        });
        if (queue.State != QueueState.Stopped) await ApplyQueueAsync();
        else
        {
            runner.StopAll();
            status.Text = queue.Games.Count == 0 ? "No games with card drops left." : $"{queue.Games.Count} games, {DropsLeftText}.";
        }
        await CheckMissingGamesAsync(games, watched);
    }

    /// <summary>Starts again after Windows did, if it was idling before, with the same game when possible.</summary>
    private void CarryOn()
    {
        carryOn = false;
        if (!preferences.WasIdling) return;
        CardGame last = queue.Games.FirstOrDefault(g => g.AppId == preferences.LastGame);
        if (last != null && queue.CanSwitchTo(last)) queue.SwitchTo(last);
        else queue.Start();
    }

    /// <summary>Saves whether it is idling, and what, so it can carry on after a restart or a crash.</summary>
    private void RememberIdling()
    {
        if (!loaded) return;
        bool idling = queue.State == QueueState.Running || pausedForGame != null;
        uint game = idling ? queue.Current?.AppId ?? 0 : 0;
        if (preferences.WasIdling == idling && preferences.LastGame == game) return;
        preferences.WasIdling = idling;
        preferences.LastGame = game;
        SavePreferences();
    }

    /// <summary>
    /// The badge list leaves out finished games, so a followed game that is gone from it either dropped
    /// its last cards or is no longer owned. Its own page tells which.
    /// </summary>
    private async Task CheckMissingGamesAsync(List<CardGame> games, uint? watched)
    {
        // An empty list may also be a page that could not be read; the next load tries again.
        if (games.Count > 0)
        {
            foreach (uint appId in history.KnownGames.Except(games.Select(g => g.AppId)).Take(10))
            {
                try
                {
                    int? left = await browser.GetDropsRemainingAsync(appId);
                    UpdateHistory(() =>
                    {
                        if (left == null) history.Forget(appId);
                        else history.Update(appId, null, left.Value, appId == watched, DateTimeOffset.Now);
                    });
                }
                catch (InvalidOperationException)
                {
                    break; // the website is having trouble; the next load tries again
                }
            }
        }
        UpdateHistory(history.Save);
    }

    private void UpdateHistory(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never worth interrupting idling for.
            if (!IsDisposed) status.Text = "The drop history could not be saved: " + ex.Message;
        }
    }

    private string DropsLeftText => $"{queue.Games.Sum(g => g.DropsRemaining)} card drops left";

    private async Task StartOrPauseAsync()
    {
        if (queue.State == QueueState.Running)
        {
            queue.Pause();
            runner.StopAll();
            ClearOutage();
            status.Text = PausedText;
            return;
        }
        // Resuming by hand while a game is open means: idle anyway until that game closes.
        if (pausedForGame != null) playAnyway.UnionWith(GetGamesBeingPlayed().Select(g => g.AppId));
        pausedForGame = null;
        queue.Start();
        await ApplyQueueAsync();
    }

    private async Task SkipAsync()
    {
        List<CardGame> targets = SkipTargets;
        if (targets.Count == 0) return;
        foreach (CardGame game in targets) queue.Skip(game);
        await ApplyQueueAsync();
    }

    private async Task IdleNowAsync()
    {
        List<CardGame> games = SelectedGames;
        if (games.Count != 1 || !queue.CanSwitchTo(games[0])) return;
        // Like resuming by hand: idle even though a game is open.
        if (pausedForGame != null) playAnyway.UnionWith(GetGamesBeingPlayed().Select(g => g.AppId));
        pausedForGame = null;
        queue.SwitchTo(games[0]);
        await ApplyQueueAsync();
    }

    private async Task ChangeSettingsAsync()
    {
        // Not inside RunAsync: that would stop drop checks and recovery for as long as the window is open.
        bool startWithWindows = StartupEntry.IsEnabled;
        using var dialog = new SettingsForm(preferences, startWithWindows);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await RunWhenFreeAsync(async () =>
        {
            dialog.ApplyTo(preferences);
            SavePreferences();
            queue.Configure(preferences);
            if (queue.State != QueueState.Stopped) await ApplyQueueAsync();
            // Last, so a refusal by Windows is shown and doesn't stop the other settings.
            if (dialog.StartWithWindows != startWithWindows) StartupEntry.Set(dialog.StartWithWindows);
        });
    }

    private Task ChangeOrderAsync()
    {
        preferences.Sort = (GameOrder)orderBox.SelectedIndex;
        queue.Configure(preferences);
        SavePreferences();
        return Task.CompletedTask;
    }

    private void StopIdling()
    {
        runner.StopAll();
        pausedForGame = null;
        playAnyway.Clear();
        ClearOutage();
    }

    private string PausedText =>
        pausedForGame != null ? $"Paused while you play {pausedForGame}. Idling resumes when you close it."
        : queue.IsWarmingUp ? "Warm-up paused." : $"Paused on {queue.Current.Name}.";

    /// <summary>The single game, or the selected ones when several are warming up.</summary>
    private List<CardGame> SkipTargets => queue.Current != null ? [queue.Current] : SelectedGames.Where(queue.IsActive).ToList();

    /// <summary>An automatic order can't be changed by hand.</summary>
    private bool CanReorder => preferences.Sort == GameOrder.Own;

    private void ReorderSelected(Action<List<CardGame>> move)
    {
        List<CardGame> games = SelectedGames;
        if (busy || games.Count == 0 || !CanReorder) return;
        move(games);
        preferences.UpdateFrom(queue);
        SavePreferences();
        scrollToSelection = true;
        UpdateUi();
    }

    /// <summary>Fills the right-click menu with what applies to the selected games.</summary>
    private void OnRowMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
    {
        rowMenu.Items.Clear();
        List<CardGame> games = SelectedGames;
        e.Cancel = busy || signingIn || games.Count == 0;
        if (e.Cancel) return;

        void Add(string text, int count, Func<Task> action)
        {
            if (count > 0) rowMenu.Items.Add(count > 1 ? $"{text} ({count})" : text, null, async (_, _) => await RunWhenFreeAsync(action));
        }
        Add("Exclude", games.Count(g => !queue.IsExcluded(g)), () => ChangeExcludedAsync("Exclude"));
        Add("Include", games.Count(queue.IsExcluded), () => ChangeExcludedAsync("Include"));
        Add("Allow", games.Count(g => queue.IsHeld(g) && !queue.IsExcluded(g)), () => ChangeExcludedAsync("Allow"));
        bool canSwitch = games.Count == 1 && queue.CanSwitchTo(games[0]);
        if (canSwitch || CanReorder) rowMenu.Items.Add(new ToolStripSeparator());
        Add("Idle now", canSwitch ? 1 : 0, IdleNowAsync);
        if (CanReorder) rowMenu.Items.Add("Idle next", null, async (_, _) =>
        {
            while (busy && !IsDisposed) await Task.Delay(100);
            if (!IsDisposed) ReorderSelected(queue.MoveToTop);
        });
        e.Cancel = false; // Windows Forms cancels by default when the menu started out empty
    }

    private async Task ChangeExcludedAsync(string action)
    {
        List<CardGame> games = SelectedGames;
        if (games.Count == 0) return;
        bool wasActive = games.Any(queue.IsActive);
        foreach (CardGame game in games)
        {
            if (action == "Allow" && !queue.IsExcluded(game)) queue.Allow(game);
            else if (action == "Allow") continue;
            else queue.SetExcluded(game, action == "Exclude");
        }
        preferences.UpdateFrom(queue);
        SavePreferences();
        if (wasActive) await ApplyQueueAsync();
    }

    /// <summary>What the Exclude button does to these games; a mixed selection is excluded.</summary>
    private string GetExcludeAction(List<CardGame> games) =>
        games.Count > 0 && games.All(queue.IsExcluded) ? "Include"
        : games.Count > 0 && games.All(g => queue.IsHeld(g) && !queue.IsExcluded(g)) ? "Allow"
        : "Exclude";

    /// <summary>Makes the idle processes match the queue.</summary>
    private async Task ApplyQueueAsync()
    {
        if (queue.State != QueueState.Running)
        {
            runner.StopAll();
            status.Text = queue.State == QueueState.Stopped ? "Finished: nothing left to idle." : PausedText;
            return;
        }
        // Check Steam first: while it's closed, its record of running games can be out of date.
        if (GetSteamProblem() is string problem)
        {
            WaitForSteam(problem);
            return;
        }
        if (SteamClient.ActiveSteamId != account)
        {
            // Waiting can't fix this one, so stop and tell the user.
            queue.Pause();
            runner.StopAll();
            ClearOutage();
            throw new InvalidOperationException("Steam and Card Idler use different accounts. Sign in to the same one in both, then press Resume.");
        }
        if (PauseIfPlaying()) return;

        try
        {
            steamProcessId = SteamClient.ProcessId;
            List<uint> refused;
            do
            {
                uint[] appIds = queue.Active.Select(g => g.AppId).ToArray();
                refused = await runner.SetGamesAsync(appIds, new Progress<int>(count =>
                {
                    if (busy && appIds.Length > 1) status.Text = $"Starting games: {count} of {appIds.Length}...";
                }));
                foreach (uint appId in refused) queue.PassOver(appId); // others take their places
            }
            while (refused.Count > 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // If one game keeps failing, let the others have a turn. The user's order stays as it is.
            if (++startFailures % 3 == 0 && ex is GameStartException failure) queue.PassOver(failure.AppId);
            WaitForSteam(ex.Message);
            return;
        }
        ClearOutage();
        queue.ClearPassedOver();
        lastTick = DateTime.UtcNow;
        ScheduleCheck();
    }

    private static string GetSteamProblem() =>
        SteamClient.ProcessId == null ? "Steam is closed."
        : SteamClient.ActiveSteamId == null ? "Steam isn't signed in."
        : null;

    /// <summary>Stops the idle processes and tries again in a minute, until it works or the user pauses.</summary>
    private void WaitForSteam(string problem)
    {
        runner.StopAll();
        outageStart ??= DateTime.Now;
        retryAt = DateTime.Now.AddMinutes(1);
        ShowCountdown(() => $"Waiting for Steam: {problem} Trying again in {TimeUntil(retryAt)}.");

        // Steam often restarts to update; only speak up when it isn't sorting itself out.
        if (outageNotified || DateTime.Now - outageStart < TimeSpan.FromMinutes(5)) return;
        outageNotified = true;
        tray.Notify("Idling is waiting for Steam", problem + " It continues by itself once Steam is ready.", ToolTipIcon.Warning);
    }

    private void ClearOutage()
    {
        retryAt = null;
        outageStart = null;
        outageNotified = false;
        startFailures = 0;
    }

    private List<(uint AppId, string Name)> GetGamesBeingPlayed() =>
        SteamClient.GetRunningGames().Where(g => !runner.IsOurs(g.AppId)).ToList();

    /// <summary>Pauses, to resume by itself later, when the user is playing a real game.</summary>
    private bool PauseIfPlaying()
    {
        List<(uint AppId, string Name)> playing = GetGamesBeingPlayed();
        playAnyway.IntersectWith(playing.Select(g => g.AppId)); // forget games that have closed
        playing.RemoveAll(g => playAnyway.Contains(g.AppId));
        if (!preferences.PauseWhilePlaying || playing.Count == 0) return false;

        queue.Pause();
        runner.StopAll();
        ClearOutage();
        pausedForGame = playing[0].Name;
        quietTicks = 0;
        status.Text = PausedText;
        return true;
    }

    /// <summary>Resumes once no game has been open for two checks in a row.</summary>
    private async Task ResumeAfterPlayingAsync()
    {
        if (SteamClient.ProcessId == null) return;
        quietTicks = preferences.PauseWhilePlaying && GetGamesBeingPlayed().Count > 0 ? 0 : quietTicks + 1;
        if (quietTicks < 2) return;
        await RunAsync(async () =>
        {
            pausedForGame = null;
            queue.Start();
            await ApplyQueueAsync();
        });
    }

    private void ScheduleCheck()
    {
        nextCheck = DateTime.Now + CheckInterval;
        ShowProgress();
    }

    private void ShowProgress()
    {
        if (queue.IsWarmingUp)
        {
            status.Text = $"Warming up {queue.Active.Count} games to {preferences.WarmUpHours:0.#} hours each. " +
                          $"About {WarmUpTimeLeft} left for this group.";
        }
        else ShowCountdown(() => $"Idling {queue.Current?.Name}. Next check in {TimeUntil(nextCheck)}. {DropsLeftText}.");
    }

    private string WarmUpTimeLeft
    {
        get
        {
            var left = TimeSpan.FromHours(queue.WarmUpHoursLeft);
            return $"{(int)left.TotalHours} h {left.Minutes} min";
        }
    }

    private void UpdateNowPanel()
    {
        nowPanel.Visible = !signingIn && queue.Games.Count > 0;
        if (queue.State == QueueState.Stopped)
        {
            nowPanel.Update(null, queue.Games.Count == 0 ? "" : "Not idling",
                queue.Games.Count == 0 ? "" : queue.HasWork ? "Press Start to collect cards." : "No games left to idle.");
            return;
        }
        string title = queue.Current?.Name ?? (queue.Active.Count == 1 ? "1 game" : $"{queue.Active.Count} games");
        int cards = queue.Active.Sum(g => g.DropsRemaining);
        if (queue.State == QueueState.Paused)
            nowPanel.Update(queue.Current, title, pausedForGame != null ? $"Paused while you play {pausedForGame}" : "Paused", cards);
        else if (retryAt != null) nowPanel.Update(queue.Current, title, "Waiting for Steam", cards, TimeUntil(retryAt), "Next try");
        else if (queue.IsWarmingUp) nowPanel.Update(null, title, "Warming up", cards, WarmUpTimeLeft, "Group ready in");
        else nowPanel.Update(queue.Current, title, "Idling now", cards, TimeUntil(nextCheck), "Next check");
    }

    private static string TimeUntil(DateTime? time) => Countdown.Format((time ?? DateTime.Now) - DateTime.Now);

    private void ShowCountdown(Func<string> text)
    {
        countdownText = text;
        status.Text = countdownShown = text();
    }

    /// <summary>Updates the time left, unless another message has taken its place.</summary>
    private void UpdateCountdown()
    {
        if (countdownText != null && status.Text == countdownShown) ShowCountdown(countdownText);
    }

    private async Task OnTickAsync()
    {
        if (busy) return;
        UpdateCountdown();
        UpdateNowPanel();
        if (connectAt != null)
        {
            if (DateTime.Now >= connectAt && !signingIn) await RunAsync(ConnectAsync);
            return;
        }
        if (pausedForGame != null)
        {
            await ResumeAfterPlayingAsync();
            return;
        }
        if (queue.State != QueueState.Running) return;
        if (retryAt != null)
        {
            if (DateTime.Now >= retryAt) await RunAsync(ApplyQueueAsync);
            return;
        }
        string problem = GetSteamProblem()
            ?? (SteamClient.ProcessId != steamProcessId ? "Steam restarted."
                : !runner.AllAlive ? "An idled game was stopped." : null);
        if (problem != null)
        {
            WaitForSteam(problem);
            UpdateUi();
            return;
        }
        if (SteamClient.ActiveSteamId != account)
        {
            await RunAsync(ApplyQueueAsync); // stops and explains
            return;
        }
        if (PauseIfPlaying())
        {
            UpdateUi();
            return;
        }

        // Cap the step so time the PC spent asleep isn't counted as playtime.
        TimeSpan elapsed = DateTime.UtcNow - lastTick;
        lastTick = DateTime.UtcNow;
        bool wasWarmingUp = queue.IsWarmingUp;
        if (elapsed > TimeSpan.FromSeconds(30)) elapsed = TimeSpan.FromSeconds(30);
        if (queue.Current != null) history.AddIdleTime(queue.Current.AppId, elapsed);
        bool changed = queue.AddPlaytime(elapsed);
        if (changed)
        {
            if (wasWarmingUp && !queue.IsWarmingUp && queue.Current != null)
                tray.Notify("Warm-up is done", $"Now collecting cards from {queue.Current.Name}.");
            await RunAsync(ApplyQueueAsync);
        }
        else if (queue.IsWarmingUp)
        {
            ShowProgress();
            UpdateUi();
        }
        else if (signingIn)
        {
            // The browser is showing the sign-in page, so drops can't be checked, but one game shouldn't idle forever.
            if (IsStalled) await RunAsync(async () => await MoveOnIfStalledAsync());
            else UpdateUi();
        }
        else if (DateTime.Now >= nextCheck) await RunAsync(CheckDropsAsync);
        else UpdateUi();
    }

    private async Task CheckDropsAsync()
    {
        CardGame game = queue.Current;
        int? drops = null;
        string problem = "its drop count could not be read.";
        try
        {
            drops = await browser.GetDropsRemainingAsync(game.AppId);
        }
        catch (InvalidOperationException ex)
        {
            sessionExpired = ex is SignedOutException;
            problem = "the check failed: " + ex.Message;
        }

        if (drops != null)
        {
            sessionExpired = false;
            lastCheckAlert = default;
            queue.UpdateDrops(game.AppId, drops);
            UpdateHistory(() =>
            {
                history.Update(game.AppId, game.Name, drops.Value, true, DateTimeOffset.Now);
                history.Save();
            });
        }

        // Also when the count is unknown, so an expired sign-in can't leave one game idling forever.
        if (await MoveOnIfStalledAsync()) return;

        if (drops == null)
        {
            // A website hiccup shouldn't stop idling; keep going and retry at the next check.
            nextCheck = DateTime.Now + CheckInterval;
            ShowCountdown(() => $"Still idling {game.Name}, but {problem} Trying again in {TimeUntil(nextCheck)}.");
            if (DateTime.Now - lastCheckAlert < TimeSpan.FromHours(1)) return; // remind hourly, not every check
            lastCheckAlert = DateTime.Now;
            tray.Notify(sessionExpired ? "Sign in to Steam again" : "Could not check card drops", problem, ToolTipIcon.Warning);
            return;
        }
        if (queue.Current == game)
        {
            ScheduleCheck();
            return;
        }
        tray.Notify(game.Name + " is done", queue.IsWarmingUp ? "Next: warming up more games."
            : queue.Current == null ? "Nothing left to idle." : $"Next: {queue.Current.Name}.");
        await ApplyQueueAsync();
    }

    private bool IsStalled => queue.Current?.HoursWithoutDrop >= preferences.StallHours;

    /// <summary>Moves the current game to the end when it hasn't dropped a card for too long. True if another game took over.</summary>
    private async Task<bool> MoveOnIfStalledAsync()
    {
        if (!IsStalled) return false;
        CardGame game = queue.Current;
        queue.Postpone();
        preferences.UpdateFrom(queue);
        SavePreferences();
        if (queue.Current == game) return false; // the only game left carries on
        tray.Notify($"No cards from {game.Name}", $"Nothing for {preferences.StallHours:0.#} hours, so it moved to the end of the list.");
        await ApplyQueueAsync();
        return true;
    }

    private void UpdateUi()
    {
        view.Visible = signingIn;
        list.Visible = filterBar.Visible = statsBar.Visible = !signingIn;
        statsBar.Update(new DropStats(history.Records, history.WaitingMinutes, DateTimeOffset.Now),
            queue.Games.Sum(g => g.DropsRemaining), queue.CardsToCollect);
        UpdateNowPanel();
        RememberIdling();
        UpdateList();
        UpdateButtons();
        SleepBlocker.Set(preferences.KeepAwake && queue.State == QueueState.Running);
    }

    private void UpdateButtons()
    {
        bool ready = !busy && !signingIn && account != null;
        List<CardGame> selected = SelectedGames;
        // Already at the top (or bottom) when the selection is exactly the first (or last) rows.
        bool atTop = selected.SequenceEqual(queue.Games.Take(selected.Count));
        bool atBottom = selected.SequenceEqual(queue.Games.Skip(queue.Games.Count - selected.Count));

        startButton.Text = queue.State switch
        {
            QueueState.Running => "Pause", QueueState.Paused => "Resume", _ => "Start",
        };
        startButton.Enabled = ready && (queue.Active.Count > 0 || queue.HasWork);
        skipButton.Enabled = ready && SkipTargets.Count > 0;
        settingsButton.Enabled = !busy && !signingIn;
        nowButton.Enabled = ready && selected.Count == 1 && queue.CanSwitchTo(selected[0]);
        bool canMove = ready && selected.Count > 0 && CanReorder;
        topButton.Enabled = canMove && !atTop;
        // While searching, a move past hidden games would look like nothing happened.
        upButton.Enabled = canMove && !atTop && !IsSearching;
        downButton.Enabled = canMove && !atBottom && !IsSearching;
        excludeButton.Enabled = ready && selected.Count > 0;
        excludeButton.Text = GetExcludeAction(selected) + (selected.Count > 1 ? $" {selected.Count}" : "");
        refreshButton.Enabled = ready;
        accountButton.Enabled = !busy && view.CoreWebView2 != null;
        accountButton.Text = signingIn ? "Cancel" : sessionExpired ? "Sign in again" : account != null ? "Sign out" : "Sign in";

        string tooltip = queue.State switch
        {
            QueueState.Running when retryAt != null => "Card Idler (waiting for Steam)",
            QueueState.Running when queue.IsWarmingUp => $"Warming up {queue.Active.Count} games",
            QueueState.Running => $"Idling {queue.Current.Name}", QueueState.Paused => "Card Idler (paused)", _ => "Card Idler",
        };
        tray.Update(tooltip, startButton.Text, startButton.Enabled, skipButton.Enabled);
    }

    private bool IsSearching => !string.IsNullOrWhiteSpace(searchBox.Text);

    /// <summary>Updates rows in place, so the selection and scroll position survive.</summary>
    private void UpdateList()
    {
        HashSet<uint> selectedIds = SelectedIds;
        list.UpdateRows(() => UpdateRows(selectedIds));
        scrollToSelection = false;
    }

    private void UpdateRows(HashSet<uint> selectedIds)
    {
        List<CardGame> shown = queue.Games.Where(g => GameSearch.Matches(g.Name, searchBox.Text)).ToList();
        searchCount.Text = IsSearching ? $"{shown.Count} of {queue.Games.Count} games" : "";
        while (list.Items.Count > shown.Count) list.Items.RemoveAt(list.Items.Count - 1);
        while (list.Items.Count < shown.Count) list.Items.Add(new ListViewItem(["", "", "", ""]));

        for (int i = 0; i < shown.Count; i++)
        {
            CardGame game = shown[i];
            string state = queue.IsActive(game)
                ? (queue.State != QueueState.Running ? "Paused" : retryAt != null ? "Waiting for Steam" : queue.IsWarmingUp ? "Warming up" : "Idling")
                : game.DropsRemaining == 0 ? "Done"
                : queue.IsExcluded(game) ? "Excluded"
                : queue.IsHeld(game) ? "Held (under 2 hours)"
                : queue.IsSkipped(game) ? "Skipped" : "Waiting";
            string[] cells = [game.Name, game.DropsRemaining.ToString(), game.HoursPlayed.ToString("0.0"), state];

            ListViewItem item = list.Items[i];
            item.Tag = game.AppId;
            int icon = icons.GetIndex(game);
            if (item.ImageIndex != icon) item.ImageIndex = icon;
            for (int c = 0; c < cells.Length; c++)
                if (item.SubItems[c].Text != cells[c]) item.SubItems[c].Text = cells[c];
            item.ForeColor = queue.IsExcluded(game) || queue.IsHeld(game) ? SystemColors.GrayText : list.ForeColor;

            bool select = selectedIds.Contains(game.AppId);
            if (item.Selected != select)
            {
                item.Selected = select;
                if (select) item.Focused = true;
            }
            if (select && scrollToSelection) item.EnsureVisible();
        }
    }
}
