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
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly Button accountButton = MakeButton("Sign in");
    private readonly Button refreshButton = MakeButton("Refresh");
    private readonly Button startButton = MakeButton("Start");
    private readonly Button skipButton = MakeButton("Skip");
    private readonly Button upButton = MakeButton("Move up");
    private readonly Button downButton = MakeButton("Move down");
    private readonly Button excludeButton = MakeButton("Exclude");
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
    private bool checkFailureNotified;
    private DateTime nextCheck;

    public MainForm()
    {
        Text = "Card Idler " + Application.ProductVersion.Split('+')[0]; // drop the commit id
        Icon = TrayIcon.CreateImage();
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 620);
        MinimumSize = new Size(560, 400);
        StartPosition = FormStartPosition.CenterScreen;

        list.Columns.Add("Game", 380);
        list.Columns.Add("Drops left", 90, HorizontalAlignment.Right);
        list.Columns.Add("Hours", 80, HorizontalAlignment.Right);
        list.Columns.Add("Status", 130);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        toolbar.Controls.AddRange([startButton, skipButton, upButton, downButton, excludeButton, refreshButton, accountButton]);
        Controls.AddRange([list, view, toolbar, status]);

        browser = new CommunityBrowser(view);
        tray = new TrayIcon(Icon, ShowFromTray,
            async () => await RunAsync(StartOrPauseAsync), async () => await RunAsync(SkipAsync), ExitApp);

        startButton.Click += async (_, _) => await RunAsync(StartOrPauseAsync);
        skipButton.Click += async (_, _) => await RunAsync(SkipAsync);
        upButton.Click += (_, _) => MoveSelected(-1);
        downButton.Click += (_, _) => MoveSelected(1);
        excludeButton.Click += async (_, _) => await RunAsync(ToggleExcludedAsync);
        refreshButton.Click += async (_, _) => await RunAsync(LoadGamesAsync);
        accountButton.Click += async (_, _) => await RunAsync(AccountClickedAsync);
        list.SelectedIndexChanged += (_, _) => { if (!updatingList) UpdateButtons(); };
        timer.Tick += async (_, _) => await OnTickAsync();

        // Shown fires only once, so reopening from the tray doesn't initialize again.
        Shown += async (_, _) => { busy = false; await RunAsync(InitializeAsync); };
        FormClosing += OnFormClosing;
        FormClosed += (_, _) => { timer.Stop(); runner.Dispose(); tray.Dispose(); };
        UpdateUi();
    }

    private CardGame Selected =>
        list.SelectedItems.Count == 1 ? queue.Games.FirstOrDefault(g => g.AppId == (uint)list.SelectedItems[0].Tag) : null;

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
        else if (account != null)
        {
            runner.Stop();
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
        if (!signingIn || busy) return;
        status.Text = "Sign in on Steam's page: " + view.Source.Host;
        await RunAsync(async () =>
        {
            ulong? id = BadgeParser.GetSignedInSteamId(await browser.ReadCurrentPageAsync());
            if (id == null) return;
            account = id;
            signingIn = false;
            UpdateUi();
            await LoadGamesAsync();
        });
    }

    private async Task LoadGamesAsync()
    {
        runner.Stop();
        queue.Clear();
        queue.Load(await browser.GetGamesAsync(new Progress<string>(text => { if (busy) status.Text = text; })), preferences);
        status.Text = queue.Games.Count == 0
            ? "No games with card drops left."
            : $"{queue.Games.Count} games, {queue.Games.Sum(g => g.DropsRemaining)} card drops left.";
    }

    private async Task StartOrPauseAsync()
    {
        if (queue.State == QueueState.Running)
        {
            queue.Pause();
            runner.Stop();
            status.Text = $"Paused on {queue.Current.Name}.";
            return;
        }
        queue.Start();
        await ApplyQueueAsync();
    }

    private async Task SkipAsync()
    {
        queue.Skip();
        await ApplyQueueAsync();
    }

    private void MoveSelected(int offset)
    {
        CardGame game = Selected;
        if (busy || game == null) return;
        queue.Move(game, offset);
        preferences.UpdateFrom(queue);
        SavePreferences();
        UpdateUi();
    }

    private async Task ToggleExcludedAsync()
    {
        CardGame game = Selected;
        if (game == null) return;
        bool exclude = !queue.IsExcluded(game);
        bool wasCurrent = game == queue.Current;
        queue.SetExcluded(game, exclude);
        preferences.UpdateFrom(queue);
        SavePreferences();
        if (wasCurrent) await ApplyQueueAsync();
    }

    /// <summary>Makes the idle process match the queue.</summary>
    private async Task ApplyQueueAsync()
    {
        runner.Stop();
        if (queue.State != QueueState.Running)
        {
            status.Text = queue.Current == null ? "Finished: nothing left to idle." : $"Paused on {queue.Current.Name}.";
            return;
        }

        try
        {
            CheckSteamAccount();
            await runner.StartAsync(queue.Current.AppId);
        }
        catch
        {
            queue.Pause();
            throw;
        }
        ScheduleCheck();
    }

    private void CheckSteamAccount()
    {
        if (!SteamClient.IsRunning) throw new InvalidOperationException("Open Steam first, then press Start.");
        if (SteamClient.ActiveSteamId is ulong active && active != account)
            throw new InvalidOperationException("The Steam app is signed in to a different account than this window.");
    }

    private void ScheduleCheck()
    {
        nextCheck = DateTime.Now + CheckInterval;
        status.Text = $"Idling {queue.Current.Name}. Next check at {nextCheck:t}.";
    }

    private async Task OnTickAsync()
    {
        if (busy || queue.State != QueueState.Running) return;
        if (!runner.IsAlive || !SteamClient.IsRunning)
        {
            queue.Pause();
            runner.Stop();
            status.Text = "Idling stopped because Steam closed. Press Resume when it is open again.";
            tray.Notify("Idling stopped", "Steam closed. Resume when it is open again.", ToolTipIcon.Warning);
            UpdateUi();
            return;
        }
        if (DateTime.Now >= nextCheck) await RunAsync(CheckDropsAsync);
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
            problem = "the check failed: " + ex.Message;
        }

        if (drops == null)
        {
            // A website hiccup shouldn't stop idling; keep going and retry at the next check.
            nextCheck = DateTime.Now + CheckInterval;
            status.Text = $"Still idling {game.Name}, but {problem}";
            if (!checkFailureNotified) tray.Notify("Could not check card drops", status.Text, ToolTipIcon.Warning);
            checkFailureNotified = true; // once per run of failures, not every 10 minutes
            return;
        }

        checkFailureNotified = false;
        queue.UpdateDrops(game.AppId, drops);
        if (queue.Current == game)
        {
            ScheduleCheck();
            return;
        }
        tray.Notify(game.Name + " is done", queue.Current == null ? "Nothing left to idle." : $"Next: {queue.Current.Name}.");
        await ApplyQueueAsync();
    }

    private void UpdateUi()
    {
        view.Visible = signingIn;
        list.Visible = !signingIn;
        UpdateList();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool ready = !busy && !signingIn && account != null;
        CardGame selected = Selected;
        int index = selected == null ? -1 : queue.Games.IndexOf(selected);

        startButton.Text = queue.State switch
        {
            QueueState.Running => "Pause", QueueState.Paused => "Resume", _ => "Start",
        };
        startButton.Enabled = ready && (queue.Current != null || queue.HasWork);
        skipButton.Enabled = ready && queue.Current != null;
        upButton.Enabled = ready && index > 0;
        downButton.Enabled = ready && index >= 0 && index < queue.Games.Count - 1;
        excludeButton.Enabled = ready && selected != null;
        excludeButton.Text = selected != null && queue.IsExcluded(selected) ? "Include" : "Exclude";
        refreshButton.Enabled = ready;
        accountButton.Enabled = !busy && view.CoreWebView2 != null;
        accountButton.Text = signingIn ? "Cancel" : account != null ? "Sign out" : "Sign in";

        string tooltip = queue.State switch
        {
            QueueState.Running => $"Idling {queue.Current.Name}", QueueState.Paused => "Card Idler (paused)", _ => "Card Idler",
        };
        tray.Update(tooltip, startButton.Text, startButton.Enabled, skipButton.Enabled);
    }

    /// <summary>Updates rows in place, so the selection and scroll position survive.</summary>
    private void UpdateList()
    {
        uint? selectedId = Selected?.AppId;
        updatingList = true;
        list.BeginUpdate();
        while (list.Items.Count > queue.Games.Count) list.Items.RemoveAt(list.Items.Count - 1);
        while (list.Items.Count < queue.Games.Count) list.Items.Add(new ListViewItem(["", "", "", ""]));

        for (int i = 0; i < queue.Games.Count; i++)
        {
            CardGame game = queue.Games[i];
            string state = game == queue.Current ? (queue.State == QueueState.Running ? "Idling" : "Paused")
                : game.DropsRemaining == 0 ? "Done"
                : queue.IsExcluded(game) ? "Excluded"
                : queue.IsSkipped(game) ? "Skipped" : "Waiting";
            string[] cells = [game.Name, game.DropsRemaining.ToString(), game.HoursPlayed.ToString("0.0"), state];

            ListViewItem item = list.Items[i];
            item.Tag = game.AppId;
            for (int c = 0; c < cells.Length; c++)
                if (item.SubItems[c].Text != cells[c]) item.SubItems[c].Text = cells[c];
            item.ForeColor = queue.IsExcluded(game) ? SystemColors.GrayText : list.ForeColor;

            bool select = game.AppId == selectedId;
            if (item.Selected != select) item.Selected = select;
            if (select) { item.Focused = true; item.EnsureVisible(); }
        }
        list.EndUpdate();
        updatingList = false;
    }
}
