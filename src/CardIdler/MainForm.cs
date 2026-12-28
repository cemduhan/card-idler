using CardIdler.Core;
using CardIdler.Steam;
using Microsoft.Web.WebView2.WinForms;

namespace CardIdler;

public sealed class MainForm : Form
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private static readonly string PreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardIdler", "settings.json");

    private readonly IdleQueue queue = new();
    private readonly IdleRunner runner = new();
    private readonly Preferences preferences = Preferences.Load(PreferencesPath);
    private readonly CommunityBrowser browser;
    private readonly TrayIcon tray;

    private readonly WebView2 view = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly ListView list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly Button accountButton = MakeButton("Sign in");
    private readonly Button refreshButton = MakeButton("Refresh");
    private readonly Button startButton = MakeButton("Start");
    private readonly Button skipButton = MakeButton("Skip");
    private readonly Button topButton = MakeButton("Idle next");
    private readonly Button upButton = MakeButton("Move up");
    private readonly Button downButton = MakeButton("Move down");
    private readonly Button excludeButton = MakeButton("Exclude");
    private readonly Button settingsButton = MakeButton("Settings");
    private readonly Label status = new()
    {
        Dock = DockStyle.Bottom, AutoSize = false, Height = 36, Padding = new Padding(10, 0, 10, 0),
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
    };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };

    private ulong? account;
    private bool signingIn;
    private bool busy = true;
    private bool exiting;
    private bool updatingList;
    private int dragAnchor = -1; // row where dragging over rows started
    private HashSet<uint> dragBase = []; // rows to keep selected while dragging with Ctrl
    private bool scrollToSelection;
    private bool sessionExpired; // Steam's website signed us out; idling can carry on meanwhile
    private DateTime lastCheckAlert;

    // While Steam is unavailable the queue stays Running and starting is retried.
    private DateTime? retryAt;
    private DateTime? outageStart;
    private bool outageNotified;
    private int startFailures;
    private int? steamProcessId;
    private DateTime nextCheck;
    private DateTime lastTick;
    private string pausedForGame; // name of the real game that idling is waiting for
    private int quietTicks;
    private readonly HashSet<uint> playAnyway = []; // games the user chose to keep idling alongside

    public MainForm()
    {
        Text = "Card Idler " + Application.ProductVersion.Split('+')[0]; // drop the commit id
        Icon = TrayIcon.CreateImage();
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(960, 620);
        MinimumSize = new Size(560, 400);
        StartPosition = FormStartPosition.CenterScreen;

        list.Columns.Add("Game", 540);
        list.Columns.Add("Drops left", 90, HorizontalAlignment.Right);
        list.Columns.Add("Hours", 80, HorizontalAlignment.Right);
        list.Columns.Add("Status", 170);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        toolbar.Controls.AddRange([startButton, skipButton, topButton, upButton, downButton, excludeButton, refreshButton, settingsButton, accountButton]);
        Controls.AddRange([list, view, toolbar, status]);

        browser = new CommunityBrowser(view);
        tray = new TrayIcon(Icon, ShowFromTray,
            async () => await RunAsync(StartOrPauseAsync), async () => await RunAsync(SkipAsync), ExitApp);

        startButton.Click += async (_, _) => await RunAsync(StartOrPauseAsync);
        skipButton.Click += async (_, _) => await RunAsync(SkipAsync);
        topButton.Click += (_, _) => ReorderSelected(queue.MoveToTop);
        upButton.Click += (_, _) => ReorderSelected(games => queue.Move(games, -1));
        downButton.Click += (_, _) => ReorderSelected(games => queue.Move(games, 1));
        excludeButton.Click += async (_, _) => await RunAsync(ToggleExcludedAsync);
        refreshButton.Click += async (_, _) => await RunAsync(LoadGamesAsync);
        settingsButton.Click += async (_, _) => await ChangeSettingsAsync();
        accountButton.Click += async (_, _) => await RunAsync(AccountClickedAsync);
        list.ItemDrag += OnRowDragStarted;
        list.MouseMove += OnRowDragged;
        list.MouseUp += (_, _) => dragAnchor = -1;
        list.MouseCaptureChanged += (_, _) => { if (!list.Capture) dragAnchor = -1; };
        list.KeyDown += OnListKeyDown;
        list.SelectedIndexChanged += (_, _) => { if (!updatingList) UpdateButtons(); };
        timer.Tick += async (_, _) => await OnTickAsync();

        // Shown fires only once, so reopening from the tray doesn't initialize again.
        Shown += async (_, _) => { busy = false; await RunAsync(InitializeAsync); };
        FormClosing += OnFormClosing;
        FormClosed += (_, _) => { timer.Stop(); runner.Dispose(); tray.Dispose(); SleepBlocker.Set(false); };
        UpdateUi();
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

    // Windows' list only supports drag-selecting from empty space, so dragging over rows is done here.
    private void OnRowDragStarted(object sender, ItemDragEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragBase = ModifierKeys.HasFlag(Keys.Control) ? SelectedIds : [];
        list.Capture = true;
        dragAnchor = ((ListViewItem)e.Item).Index;
    }

    private void OnRowDragged(object sender, MouseEventArgs e)
    {
        if (dragAnchor < 0 || dragAnchor >= list.Items.Count) return;
        int row = GetRowAt(e.Y);
        int first = Math.Min(dragAnchor, row), last = Math.Max(dragAnchor, row);
        updatingList = true;
        for (int i = 0; i < list.Items.Count; i++)
        {
            ListViewItem item = list.Items[i];
            bool select = (i >= first && i <= last) || dragBase.Contains((uint)item.Tag);
            if (item.Selected != select) item.Selected = select;
        }
        updatingList = false;
        list.EnsureVisible(row); // scrolls when dragging past the edge
        UpdateButtons();
    }

    /// <summary>The row at a height in the list; one beyond the visible rows when past an edge.</summary>
    private int GetRowAt(int y)
    {
        int top = list.TopItem?.Index ?? 0;
        Rectangle bounds = list.Items[top].Bounds;
        int row = top + (int)Math.Floor((y - bounds.Top) / (double)bounds.Height);
        int lastVisible = top + (list.ClientSize.Height - bounds.Top) / bounds.Height;
        return Math.Clamp(Math.Clamp(row, top - 1, lastVisible), 0, list.Items.Count - 1);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyData != (Keys.Control | Keys.A)) return;
        updatingList = true;
        foreach (ListViewItem item in list.Items) item.Selected = true;
        updatingList = false;
        UpdateButtons();
        e.SuppressKeyPress = true;
    }

    private static Button MakeButton(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(90, 32) };

    public void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApp()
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
        view.CoreWebView2.NavigationCompleted += async (_, _) => await OnSignInPageLoadedAsync();
        timer.Start();

        account = await browser.GetSignedInSteamIdAsync();
        if (account == null) status.Text = "Sign in to Steam to see your card drops.";
        else await LoadGamesAsync();
    }

    private async Task AccountClickedAsync()
    {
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
        queue.Update(games, preferences);
        if (queue.State != QueueState.Stopped) await ApplyQueueAsync();
        else
        {
            runner.StopAll();
            status.Text = queue.Games.Count == 0 ? "No games with card drops left." : $"{queue.Games.Count} games, {DropsLeftText}.";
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

    private async Task ChangeSettingsAsync()
    {
        // Not inside RunAsync: that would stop drop checks and recovery for as long as the window is open.
        using var dialog = new SettingsForm(preferences);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await RunWhenFreeAsync(async () =>
        {
            dialog.ApplyTo(preferences);
            SavePreferences();
            queue.Configure(preferences);
            if (queue.State != QueueState.Stopped) await ApplyQueueAsync();
        });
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

    private void ReorderSelected(Action<List<CardGame>> move)
    {
        List<CardGame> games = SelectedGames;
        if (busy || games.Count == 0) return;
        move(games);
        preferences.UpdateFrom(queue);
        SavePreferences();
        scrollToSelection = true;
        UpdateUi();
    }

    private async Task ToggleExcludedAsync()
    {
        List<CardGame> games = SelectedGames;
        if (games.Count == 0) return;
        string action = GetExcludeAction(games);
        bool wasActive = games.Any(queue.IsActive);
        foreach (CardGame game in games)
        {
            if (action == "Allow") queue.Allow(game);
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
        status.Text = $"Waiting for Steam: {problem} Trying again at {retryAt:t}.";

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
            var left = TimeSpan.FromHours(queue.WarmUpHoursLeft);
            status.Text = $"Warming up {queue.Active.Count} games to {preferences.WarmUpHours:0.#} hours each. " +
                          $"About {(int)left.TotalHours} h {left.Minutes} min left for this group.";
        }
        else status.Text = $"Idling {queue.Current.Name}. Next check at {nextCheck:t}. {DropsLeftText}.";
    }

    private async Task OnTickAsync()
    {
        if (busy) return;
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
        bool changed = queue.AddPlaytime(elapsed < TimeSpan.FromSeconds(30) ? elapsed : TimeSpan.FromSeconds(30));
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
        }

        // Also when the count is unknown, so an expired sign-in can't leave one game idling forever.
        if (await MoveOnIfStalledAsync()) return;

        if (drops == null)
        {
            // A website hiccup shouldn't stop idling; keep going and retry at the next check.
            nextCheck = DateTime.Now + CheckInterval;
            status.Text = $"Still idling {game.Name}, but {problem} Trying again at {nextCheck:t}.";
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
        list.Visible = !signingIn;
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
        topButton.Enabled = upButton.Enabled = ready && selected.Count > 0 && !atTop;
        downButton.Enabled = ready && selected.Count > 0 && !atBottom;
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

    /// <summary>Updates rows in place, so the selection and scroll position survive.</summary>
    private void UpdateList()
    {
        HashSet<uint> selectedIds = SelectedIds;
        updatingList = true;
        list.BeginUpdate();
        while (list.Items.Count > queue.Games.Count) list.Items.RemoveAt(list.Items.Count - 1);
        while (list.Items.Count < queue.Games.Count) list.Items.Add(new ListViewItem(["", "", "", ""]));

        for (int i = 0; i < queue.Games.Count; i++)
        {
            CardGame game = queue.Games[i];
            string state = queue.IsActive(game)
                ? (queue.State != QueueState.Running ? "Paused" : retryAt != null ? "Waiting for Steam" : queue.IsWarmingUp ? "Warming up" : "Idling")
                : game.DropsRemaining == 0 ? "Done"
                : queue.IsExcluded(game) ? "Excluded"
                : queue.IsHeld(game) ? "Held (under 2 hours)"
                : queue.IsSkipped(game) ? "Skipped" : "Waiting";
            string[] cells = [game.Name, game.DropsRemaining.ToString(), game.HoursPlayed.ToString("0.0"), state];

            ListViewItem item = list.Items[i];
            item.Tag = game.AppId;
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
        list.EndUpdate();
        updatingList = false;
        scrollToSelection = false;
    }
}
