using CardIdler.Core;
using CardIdler.Steam;
using Microsoft.Web.WebView2.WinForms;

namespace CardIdler;

public sealed class MainForm : Form
{
    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardIdler");
    private static readonly string PreferencesPath = Path.Combine(DataFolder, "settings.json");

    private readonly Preferences preferences = Preferences.Load(PreferencesPath);
    private readonly Idler idler;
    private readonly IdleQueue queue; // the idler's
    private readonly CardPrices prices = new(DataFolder, Websites.DownloadPricesAsync, Websites.DownloadRatesAsync);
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
    private readonly LinkLabel updateLink = new() { AutoSize = true, Anchor = AnchorStyles.Left, Visible = false };
    private readonly UpdateCheck updates;
    private readonly FlowLayoutPanel filterBar = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 6) };
    private readonly StatsBar statsBar = new();
    private readonly GameIcons icons = new();
    private readonly NowPanel nowPanel;
    private readonly Label status = new()
    {
        Dock = DockStyle.Bottom, AutoSize = false, Height = 30, Padding = new Padding(7, 0, 7, 0), Visible = false,
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false,
    };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };

    private bool exiting;
    private bool scrollToSelection;
    private bool startedUp;
    private bool showsValues;

    public MainForm()
    {
        string version = Application.ProductVersion.Split('+')[0]; // drop the commit id
        Text = "Card Idler " + version;
        updates = new UpdateCheck(version, preferences, Websites.DownloadLatestReleaseAsync);
        Icon = TrayIcon.CreateImage();
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1010, 620);
        MinimumSize = new Size(620, 400);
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
        FillOrderBox();
        var orderLabel = new Label { Text = "Order:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, 0, 0) };
        filterBar.Controls.AddRange([orderLabel, orderBox, searchBox, searchCount, updateLink]);
        nowPanel = new NowPanel(icons);
        Controls.AddRange([list, view, filterBar, nowPanel, toolbar, status, statsBar]);

        prices.Choice = preferences.Currency;
        browser = new CommunityBrowser(view);
        idler = new Idler(preferences, PreferencesPath, new DropHistory(DataFolder), browser, new IdleRunner(), new InstalledSteam());
        queue = idler.Queue;
        queue.PriceOf = prices.PriceOf;
        idler.Changed += () => { if (!IsDisposed) UpdateUi(); };
        idler.StatusChanged += ShowStatus;
        idler.Noticed += OnNoticed;
        idler.Failed += OnFailed;
        tray = new TrayIcon(Icon, ShowFromTray,
            async () => await idler.RunAsync(idler.StartOrPauseAsync), async () => await idler.RunAsync(() => idler.SkipAsync(SkipTargets)), ExitApp);

        startButton.Click += async (_, _) => await idler.RunAsync(idler.StartOrPauseAsync);
        skipButton.Click += async (_, _) => await idler.RunAsync(() => idler.SkipAsync(SkipTargets));
        nowButton.Click += async (_, _) => await idler.RunAsync(IdleNowAsync);
        topButton.Click += (_, _) => ReorderSelected(queue.MoveToTop);
        upButton.Click += (_, _) => ReorderSelected(games => queue.Move(games, -1));
        downButton.Click += (_, _) => ReorderSelected(games => queue.Move(games, 1));
        excludeButton.Click += async (_, _) => await idler.RunAsync(() => ChangeExcludedAsync(GetExcludeAction(SelectedGames)));
        refreshButton.Click += async (_, _) => await idler.RunAsync(idler.LoadGamesAsync);
        settingsButton.Click += async (_, _) => await ChangeSettingsAsync();
        accountButton.Click += async (_, _) => await idler.RunAsync(AccountClickedAsync);
        orderBox.SelectionChangeCommitted += async (_, _) => await idler.RunWhenFreeAsync(ChangeOrderAsync);
        searchBox.TextChanged += (_, _) => { UpdateList(); UpdateButtons(); };
        updateLink.LinkClicked += (_, _) => WebLink.Open(this, Websites.DownloadPage);
        view.NavigationCompleted += async (_, _) => await OnSignInPageLoadedAsync();
        list.SelectionChanged += UpdateButtons;
        rowMenu.Opening += OnRowMenuOpening;
        timer.Tick += async (_, _) => await OnTickAsync();

        Shown += async (_, _) => await StartUpAsync();
        Disposed += (_, _) => timer.Dispose();
        FormClosing += OnFormClosing;
        FormClosed += (_, _) => { timer.Stop(); idler.Dispose(); tray.Dispose(); icons.Dispose(); SleepBlocker.Set(false); };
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
            idler.CarryOnWhenLoaded = true;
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
        await idler.RunAsync(InitializeAsync);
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
        idler.SavePreferences();
    }

    private async Task InitializeAsync()
    {
        idler.Status = "Starting...";
        await browser.InitializeAsync();
        timer.Start();
        await idler.ConnectAsync();
    }

    /// <summary>The line above the numbers only takes up space while there is something to say.</summary>
    private void ShowStatus()
    {
        if (IsDisposed) return;
        status.Text = idler.Status;
        status.Visible = idler.Status != "";
    }

    private void OnNoticed(Notice notice)
    {
        if (IsDisposed || (notice.OnlyWhenHidden && Visible)) return;
        tray.Notify(notice.Title, notice.Text, notice.Warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    private void OnFailed(string message)
    {
        if (!IsDisposed && (!Visible || WindowState == FormWindowState.Minimized))
            tray.Notify("Card Idler needs attention", message, ToolTipIcon.Warning);
    }

    private Task AccountClickedAsync()
    {
        idler.StopConnecting();
        if (idler.SigningIn)
        {
            idler.SigningIn = false;
            idler.Status = "Sign-in cancelled.";
        }
        else if (idler.Account != null && !idler.SessionExpired)
        {
            idler.SignOut();
            prices.ForgetCurrency();
        }
        else
        {
            idler.SigningIn = true;
            idler.Status = "Sign in on Steam's page above.";
            browser.ShowSignIn();
        }
        return Task.CompletedTask;
    }

    private async Task OnSignInPageLoadedAsync()
    {
        if (!idler.SigningIn) return;
        idler.Status = "Sign in on Steam's page: " + view.Source.Host;
        // Idling carries on meanwhile, so a page can finish loading while something else is running.
        await idler.RunWhenFreeAsync(async () =>
        {
            if (!idler.SigningIn) return;
            ulong? id = BadgeParser.GetSignedInSteamId(await browser.ReadCurrentPageAsync());
            if (id == null) return;
            if (idler.Account != id) prices.ForgetCurrency();
            idler.SetAccount(id.Value);
            idler.SigningIn = false;
            UpdateUi();
            await idler.LoadGamesAsync();
        });
    }

    private async Task IdleNowAsync()
    {
        if (SelectedGames is [CardGame game]) await idler.IdleNowAsync(game);
    }

    private async Task ChangeSettingsAsync()
    {
        // Not inside RunAsync: that would stop drop checks and recovery for as long as the window is open.
        bool startWithWindows = StartupEntry.IsEnabled;
        using var dialog = new SettingsForm(preferences, startWithWindows);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await idler.RunWhenFreeAsync(async () =>
        {
            dialog.ApplyTo(preferences);
            prices.Choice = preferences.Currency;
            await idler.ApplySettingsAsync();
            // Last, so a refusal by Windows is shown and doesn't stop the other settings.
            if (dialog.StartWithWindows != startWithWindows) StartupEntry.Set(dialog.StartWithWindows);
        });
        await UpdatePricesAsync();
    }

    private void FillOrderBox()
    {
        orderBox.Items.Clear();
        orderBox.Items.AddRange(["My order", "Fewest drops first", "Most hours first"]); // same order as GameOrder
        if (preferences.ShowCardValues) orderBox.Items.Add("Most valuable first");
        orderBox.SelectedIndex = (int)preferences.Sort;
    }

    private Task ChangeOrderAsync()
    {
        preferences.Sort = (GameOrder)orderBox.SelectedIndex;
        queue.Configure(preferences);
        idler.SavePreferences();
        return Task.CompletedTask;
    }

    /// <summary>The single game, or the selected ones when several are warming up.</summary>
    private List<CardGame> SkipTargets => queue.Current != null ? [queue.Current] : SelectedGames.Where(queue.IsActive).ToList();

    /// <summary>An automatic order can't be changed by hand.</summary>
    private bool CanReorder => preferences.Sort == GameOrder.Own;

    private void ReorderSelected(Action<List<CardGame>> move)
    {
        List<CardGame> games = SelectedGames;
        if (idler.IsBusy || games.Count == 0 || !CanReorder) return;
        move(games);
        preferences.UpdateFrom(queue);
        idler.SavePreferences();
        scrollToSelection = true;
        UpdateUi();
    }

    /// <summary>Fills the right-click menu with what applies to the selected games.</summary>
    private void OnRowMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
    {
        rowMenu.Items.Clear();
        List<CardGame> games = SelectedGames;
        e.Cancel = idler.IsBusy || idler.SigningIn || games.Count == 0;
        if (e.Cancel) return;

        void Add(string text, int count, Func<Task> action)
        {
            if (count > 0) rowMenu.Items.Add(count > 1 ? $"{text} ({count})" : text, null, async (_, _) => await idler.RunWhenFreeAsync(action));
        }
        Add("Exclude", games.Count(g => !queue.IsExcluded(g)), () => ChangeExcludedAsync("Exclude"));
        Add("Include", games.Count(queue.IsExcluded), () => ChangeExcludedAsync("Include"));
        Add("Allow", games.Count(g => queue.IsHeld(g) && !queue.IsExcluded(g)), () => ChangeExcludedAsync("Allow"));
        bool canSwitch = games.Count == 1 && queue.CanSwitchTo(games[0]);
        if (canSwitch || CanReorder) rowMenu.Items.Add(new ToolStripSeparator());
        Add("Idle now", canSwitch ? 1 : 0, IdleNowAsync);
        if (CanReorder) rowMenu.Items.Add("Idle next", null, async (_, _) =>
        {
            while (idler.IsBusy && !IsDisposed) await Task.Delay(100);
            if (!IsDisposed) ReorderSelected(queue.MoveToTop);
        });
        rowMenu.Items.Add(new ToolStripSeparator());
        void AddLink(string text, string url) => rowMenu.Items.Add(new ToolStripMenuItem(text, null, (_, _) => WebLink.Open(this, url)) { Tag = url });
        if (games.Count == 1)
        {
            AddLink("Open store page", SteamPages.Store(games[0].AppId));
            AddLink("Open card page", SteamPages.Cards(games[0].AppId));
        }
        AddLink("Open my inventory", SteamPages.Inventory);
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
        idler.SavePreferences();
        if (wasActive) await idler.ApplyQueueAsync();
    }

    /// <summary>What the Exclude button does to these games; a mixed selection is excluded.</summary>
    private string GetExcludeAction(List<CardGame> games) =>
        games.Count > 0 && games.All(queue.IsExcluded) ? "Include"
        : games.Count > 0 && games.All(g => queue.IsHeld(g) && !queue.IsExcluded(g)) ? "Allow"
        : "Exclude";

    private void UpdateNowPanel()
    {
        nowPanel.Visible = !idler.SigningIn && queue.Games.Count > 0;
        if (queue.State == QueueState.Stopped)
        {
            nowPanel.Update(null, queue.Games.Count == 0 ? "" : "Not idling",
                queue.Games.Count == 0 ? "" : queue.HasWork ? "Press Start to collect cards." : "No games left to idle.");
            return;
        }
        string title = queue.Current?.Name ?? (queue.Active.Count == 1 ? "1 game" : $"{queue.Active.Count} games");
        int cards = queue.Active.Sum(g => g.DropsRemaining);
        if (queue.State == QueueState.Paused)
            nowPanel.Update(queue.Current, title, idler.PausedForGame != null ? $"Paused while you play {idler.PausedForGame}" : "Paused", cards);
        else if (idler.RetryAt != null) nowPanel.Update(queue.Current, title, "Waiting for Steam", cards, idler.TimeUntil(idler.RetryAt), "Next try");
        else if (queue.IsWarmingUp) nowPanel.Update(null, title, "Warming up", cards, idler.WarmUpTimeLeft, "Group ready in");
        else nowPanel.Update(queue.Current, title, "Idling now", cards, idler.TimeUntil(idler.NextCheck), "Next check");
    }

    private async Task OnTickAsync()
    {
        if (!idler.IsBusy) UpdateNowPanel();
        await idler.TickAsync();
        await UpdatePricesAsync();
        await CheckForUpdateAsync();
    }

    private async Task CheckForUpdateAsync()
    {
        if (IsDisposed || !updates.IsDue || !await updates.CheckAsync() || IsDisposed) return;
        idler.SavePreferences();
        UpdateUi();
    }

    /// <summary>Once a day, and only when the user turned card values on.</summary>
    private async Task UpdatePricesAsync()
    {
        if (IsDisposed || !preferences.ShowCardValues || queue.Games.Count == 0) return;
        if (prices.IsCurrencyDue && !idler.SessionExpired)
        {
            // Loads a page on Steam's website, so it has to wait its turn; the next tick tries again.
            if (idler.IsBusy || idler.SigningIn) return;
            await idler.RunAsync(() => prices.FindCurrencyAsync(browser.GetCurrencyAsync));
        }
        if (IsDisposed || !prices.IsDue) return;
        await prices.UpdateAsync();
        // Also sorts by the new prices, when that order is chosen.
        await idler.RunWhenFreeAsync(() => { queue.Configure(preferences); return Task.CompletedTask; });
    }

    private void UpdateValues()
    {
        if (showsValues != preferences.ShowCardValues)
        {
            showsValues = preferences.ShowCardValues;
            if (showsValues) list.AddColumn("Value", 60, 0.1, HorizontalAlignment.Right);
            else list.RemoveLastColumn();
            FillOrderBox();
        }
        if (!showsValues)
        {
            statsBar.UpdateValue(null);
            return;
        }
        if (prices.Updated == null)
        {
            statsBar.UpdateValue(new CardValue(null, null, "No prices yet. If the website can't be reached, the app tries again in an hour."));
            return;
        }
        long left = queue.Games.Sum(g => (long)(prices.ValueOf(g.AppId, g.DropsRemaining) ?? 0));
        long dropped = idler.History.Records.Sum(r => (long)(prices.ValueOf(r.AppId, r.Cards) ?? 0));
        int withoutPrice = queue.Games.Where(g => prices.ValueOf(g.AppId, 1) == null).Sum(g => g.DropsRemaining);
        string details = $"About what you would get for the cards left, after Steam's fees. Prices from {prices.Updated.Value.LocalDateTime:g}.";
        if (withoutPrice > 0) details += $" {withoutPrice} cards have no price and aren't counted.";
        if (prices.IsRateMissing) details += " In US dollars until there is an exchange rate; the app tries again in an hour.";
        else if (prices.ShownCurrency != Currency.Dollars)
            details += $" In {prices.ShownCurrency}, at rates by ExchangeRate-API from {prices.RatesUpdated.LocalDateTime:g}.";
        statsBar.UpdateValue(new CardValue(prices.Format(left), dropped > 0 ? prices.Format(dropped) : null, details));
    }

    private void UpdateUi()
    {
        view.Visible = idler.SigningIn;
        list.Visible = filterBar.Visible = statsBar.Visible = !idler.SigningIn;
        statsBar.Update(new DropStats(idler.History.Records, idler.History.WaitingMinutes, DateTimeOffset.Now),
            queue.Games.Sum(g => g.DropsRemaining), queue.CardsToCollect);
        updateLink.Text = updates.NewVersion == null ? "" : $"Version {updates.NewVersion} is available";
        updateLink.Visible = updateLink.Text != "";
        UpdateValues();
        UpdateNowPanel();
        UpdateList();
        UpdateButtons();
        SleepBlocker.Set(preferences.KeepAwake && queue.State == QueueState.Running);
    }

    private void UpdateButtons()
    {
        bool ready = !idler.IsBusy && !idler.SigningIn && idler.Account != null;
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
        settingsButton.Enabled = !idler.IsBusy && !idler.SigningIn;
        nowButton.Enabled = ready && selected.Count == 1 && queue.CanSwitchTo(selected[0]);
        bool canMove = ready && selected.Count > 0 && CanReorder;
        topButton.Enabled = canMove && !atTop;
        // While searching, a move past hidden games would look like nothing happened.
        upButton.Enabled = canMove && !atTop && !IsSearching;
        downButton.Enabled = canMove && !atBottom && !IsSearching;
        excludeButton.Enabled = ready && selected.Count > 0;
        excludeButton.Text = GetExcludeAction(selected) + (selected.Count > 1 ? $" {selected.Count}" : "");
        refreshButton.Enabled = ready;
        accountButton.Enabled = !idler.IsBusy && view.CoreWebView2 != null;
        accountButton.Text = idler.SigningIn ? "Cancel" : idler.SessionExpired ? "Sign in again" : idler.Account != null ? "Sign out" : "Sign in";

        string tooltip = queue.State switch
        {
            QueueState.Running when idler.RetryAt != null => "Card Idler (waiting for Steam)",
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
                ? (queue.State != QueueState.Running ? "Paused" : idler.RetryAt != null ? "Waiting for Steam" : queue.IsWarmingUp ? "Warming up" : "Idling")
                : game.DropsRemaining == 0 ? "Done"
                : queue.IsExcluded(game) ? "Excluded"
                : queue.IsHeld(game) ? "Held (under 2 hours)"
                : queue.IsSkipped(game) ? "Skipped" : "Waiting";
            List<string> cells = [game.Name, game.DropsRemaining.ToString(), game.HoursPlayed.ToString("0.0"), state];
            if (showsValues) cells.Add(prices.ValueOf(game.AppId, game.DropsRemaining) is int cents ? prices.Format(cents) : "-");

            ListViewItem item = list.Items[i];
            item.Tag = game.AppId;
            int icon = icons.GetIndex(game);
            if (item.ImageIndex != icon) item.ImageIndex = icon;
            while (item.SubItems.Count < cells.Count) item.SubItems.Add("");
            for (int c = 0; c < cells.Count; c++)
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
