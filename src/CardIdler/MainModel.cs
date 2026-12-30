using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CardIdler.Core;
using CardIdler.Steam;

namespace CardIdler;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Without a name, everything may have changed. Text that stayed the same isn't drawn again.</summary>
    protected void Refresh(string property = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

public enum Page { Games, Stats, Settings }

/// <summary>What the window shows and what its buttons do. Has no controls, so it can be tested without a window.</summary>
public sealed class MainModel : Observable, IDisposable
{
    private readonly Preferences preferences;
    private readonly IBrowser browser;
    private readonly CardPrices prices;
    private readonly UpdateCheck updates;
    private readonly GamePictures pictures;
    private readonly IdleQueue queue; // the idler's

    private string search = "";
    private Page page;
    private bool syncing, disposed, startedUp;
    private HashSet<uint> selectedIds = [];
    private CancellationTokenSource settingsDelay;
    private (int Records, DateTime Day, string Currency, DateTimeOffset? Prices) statsShown = (-1, default, null, null);

    public MainModel(Preferences preferences, string preferencesPath, DropHistory history, IBrowser browser, IIdleRunner runner, ISteam steam,
        CardPrices prices, UpdateCheck updates, GamePictures pictures)
    {
        this.preferences = preferences;
        this.browser = browser;
        this.prices = prices;
        this.updates = updates;
        this.pictures = pictures;
        prices.Choice = preferences.Currency;
        Idler = new Idler(preferences, preferencesPath, history, browser, runner, steam);
        queue = Idler.Queue;
        queue.PriceOf = prices.PriceOf;
        Idler.Changed += Update;
        Idler.StatusChanged += () => { Refresh(nameof(Status)); Refresh(nameof(HasStatus)); };
        browser.PageLoaded += async () => await OnPageLoadedAsync();
        Settings.Edited += async () => await OnSettingsEditedAsync();
        Settings.Read(preferences, false);
        Update();
    }

    public Idler Idler { get; }
    public SettingsModel Settings { get; } = new();
    public Func<bool> StartsWithWindows { get; init; } = () => false;
    public Action<bool> SetStartWithWindows { get; init; } = _ => { };

    /// <summary>How long to wait for the next change before using changed settings.</summary>
    public TimeSpan SettingsDelay { get; init; } = TimeSpan.FromMilliseconds(700);

    /// <summary>The rows were moved or replaced; these are the ones to select.</summary>
    public event Action<IReadOnlyList<int>> SelectionLost;

    public ObservableCollection<GameRow> Rows { get; } = [];

    // ---- Starting and ticking

    public async Task StartUpAsync(bool carryOn)
    {
        if (startedUp) return;
        startedUp = true;
        Idler.CarryOnWhenLoaded = carryOn;
        Settings.Read(preferences, StartsWithWindows());
        await Idler.RunAsync(async () =>
        {
            Idler.Status = "Starting...";
            await browser.InitializeAsync();
            _ = KeepTickingAsync();
            await Idler.ConnectAsync();
        });
    }

    private async Task KeepTickingAsync()
    {
        while (!disposed)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            try
            {
                if (!disposed) await TickAsync();
            }
            catch (Exception ex)
            {
                Idler.Status = "Something went wrong: " + ex.Message; // and tries again at the next tick
            }
        }
    }

    public async Task TickAsync()
    {
        if (!Idler.IsBusy) Refresh(); // the time left
        await Idler.TickAsync();
        await UpdatePricesAsync();
        if (disposed || !updates.IsDue || !await updates.CheckAsync() || disposed) return;
        Idler.SavePreferences();
        Update();
    }

    /// <summary>Once a day, and only when the user turned card values on.</summary>
    private async Task UpdatePricesAsync()
    {
        if (disposed || !preferences.ShowCardValues || queue.Games.Count == 0) return;
        if (prices.IsCurrencyDue && !Idler.SessionExpired)
        {
            // Loads a page on Steam's website, so it has to wait its turn; the next tick tries again.
            if (Idler.IsBusy || Idler.SigningIn) return;
            await Idler.RunAsync(() => prices.FindCurrencyAsync(browser.GetCurrencyAsync));
        }
        if (disposed || !prices.IsDue) return;
        await prices.UpdateAsync();
        // Also sorts by the new prices, when that order is chosen.
        await Idler.RunWhenFreeAsync(() => { queue.Configure(preferences); return Task.CompletedTask; });
    }

    // ---- What the window shows

    public Page Page { get => page; set { page = value; Refresh(); } }
    public bool OnGames => page == Page.Games && !SigningIn;
    public bool OnStats => page == Page.Stats && !SigningIn;
    public bool OnSettings => page == Page.Settings && !SigningIn;
    public bool OnOtherPage => page != Page.Games && !SigningIn;
    public string PageTitle => page.ToString();
    public bool SigningIn => Idler.SigningIn;
    public bool ShowNumbers => !SigningIn && Idler.Account != null;

    public string Search { get => search; set { search = value ?? ""; Update(); } }
    private bool IsSearching => !string.IsNullOrWhiteSpace(search);
    public string SearchCount => IsSearching ? $"{Rows.Count} of {queue.Games.Count}" : "";
    public string EmptyText => Rows.Count > 0 || Idler.IsBusy ? "" : queue.Games.Count > 0 ? "No games match your search."
        : Idler.Account == null ? "" : "No games with card drops left.";

    public string Status => Idler.Status;
    public bool HasStatus => Idler.Status != "" || HasUpdate;
    public string UpdateText => updates.NewVersion == null ? "" : $"Version {updates.NewVersion} is available";
    public bool HasUpdate => updates.NewVersion != null;

    // The banner
    public double BannerHeight => SigningIn ? 104 : 176;
    public bool HasBannerPicture => BannerPicture != null;
    public Bitmap BannerPicture => queue.State != QueueState.Stopped && queue.Current != null && !SigningIn ? pictures.GetWide(queue.Current.AppId) : null;

    public string BannerTitle => SigningIn ? "Sign in to Steam"
        : queue.State == QueueState.Stopped ? (Idler.Account == null ? "Card Idler" : "Not idling")
        : queue.Current?.Name ?? (queue.Active.Count == 1 ? "1 game" : $"{queue.Active.Count} games");

    public string BannerState => SigningIn || queue.State == QueueState.Stopped ? ""
        : queue.State == QueueState.Paused ? (Idler.PausedForGame != null ? $"Paused while you play {Idler.PausedForGame}" : "Paused")
        : Idler.RetryAt != null ? "Waiting for Steam" : queue.IsWarmingUp ? "Warming up" : "Idling now";

    public string BannerDetails
    {
        get
        {
            if (SigningIn) return "Your password goes to Steam's own page. Card Idler doesn't read it.";
            if (queue.State == QueueState.Stopped)
                return Idler.Account == null ? "Collects the trading cards your Steam games still have for you."
                    : queue.HasWork ? "Press Start to collect cards." : queue.Games.Count > 0 ? "No games left to idle." : "";
            int cards = queue.Active.Sum(g => g.DropsRemaining);
            return $"{Count(cards, "card")} left in {(queue.Current != null ? "this game" : "these games")}";
        }
    }

    public string TimeLeft => queue.State != QueueState.Running || SigningIn ? ""
        : Idler.RetryAt != null ? Idler.TimeUntil(Idler.RetryAt)
        : queue.IsWarmingUp ? Idler.WarmUpTimeLeft : Idler.TimeUntil(Idler.NextCheck);
    public string TimeCaption => Idler.RetryAt != null ? "until the next try" : queue.IsWarmingUp ? "until this group is ready" : "until the next check";
    public bool HasTimeLeft => TimeLeft != "";

    // Buttons
    private bool Ready => !Idler.IsBusy && !SigningIn && Idler.Account != null;
    public string StartText => queue.State switch { QueueState.Running => "Pause", QueueState.Paused => "Resume", _ => "Start" };
    public bool CanStart => Ready && (queue.Active.Count > 0 || queue.HasWork);
    public bool CanSkip => Ready && SkipTargets.Count > 0;
    public bool CanRefresh => Ready;
    public bool ShowIdleButtons => !SigningIn && Idler.Account != null;
    public bool ShowSignInButton => SigningIn || Idler.Account == null || Idler.SessionExpired;
    public string SignInText => SigningIn ? "Cancel" : Idler.SessionExpired ? "Sign in again" : "Sign in";
    public bool CanUseAccount => !Idler.IsBusy && browser.IsReady;
    public bool CanSignOut => CanUseAccount && !SigningIn && Idler.Account != null;
    public string AccountText => Idler.Account == null ? "Not signed in" : Idler.SessionExpired ? "Steam signed you out" : "Signed in to Steam";

    // The tray icon, and Windows
    public string TrayText => queue.State switch
    {
        QueueState.Running when Idler.RetryAt != null => "Card Idler (waiting for Steam)",
        QueueState.Running when queue.IsWarmingUp => $"Warming up {queue.Active.Count} games",
        QueueState.Running => $"Idling {queue.Current?.Name}", QueueState.Paused => "Card Idler (paused)", _ => "Card Idler",
    };
    public bool KeepsAwake => preferences.KeepAwake && queue.State == QueueState.Running;

    /// <summary>True the first time the window is closed to the tray.</summary>
    public bool ShouldExplainTray()
    {
        if (preferences.TrayNoticeShown) return false;
        preferences.TrayNoticeShown = true;
        Idler.SavePreferences();
        return true;
    }

    private static string Count(int number, string thing) => $"{number} {thing}{(number == 1 ? "" : "s")}";

    // ---- The numbers and the stats page

    private DropStats stats = new([], 0, DateTimeOffset.Now);
    private int CardsInList => queue.Games.Sum(g => g.DropsRemaining);
    private int CardsLeftOut => CardsInList - queue.CardsToCollect;

    public string CardsLeft => CardsInList.ToString();
    public string CardsLeftHint => CardsLeftOut == 0 ? "In all listed games." : $"In all listed games. {CardsLeftOut} of them are in games that are excluded or left out under 2 hours.";
    public string CardsToday => stats.Today.ToString();

    private DropRecord LastCard => Idler.History.Records.LastOrDefault();
    public string SinceLastCard => LastCard == null ? "-" : DropStats.FormatTime(Math.Max(0, (DateTimeOffset.Now - LastCard.Time).TotalMinutes));
    public string LastCardHint => LastCard == null ? "No cards recorded yet." : $"{DropRow.Title(LastCard)}, {DropRow.FormatTime(LastCard)}. Cards are noticed at the drop check.";
    public string PerCard => stats.MinutesPerCard == null ? "-" : DropStats.FormatTime(stats.MinutesPerCard.Value);
    public string PerCardCaption => stats.MinutesPerCard == null ? $"Per card ({stats.TimedCards} of {DropStats.EnoughTimedCards})" : "Per card";
    public string PerCardHint => "Idle time divided by the cards it gave. Only games idled one at a time while the app watched them count." +
        (stats.MinutesPerCard == null ? $" Appears after {DropStats.EnoughTimedCards} such cards." : "");
    public string AllTimeLeft => stats.MinutesPerCard == null ? "-" : DropStats.FormatTime(stats.MinutesPerCard.Value * queue.CardsToCollect);

    public bool ShowValues => preferences.ShowCardValues;
    public string ValueLeft => prices.Updated == null ? "-" : prices.Format(queue.Games.Sum(g => (long)(prices.ValueOf(g.AppId, g.DropsRemaining) ?? 0)));
    public string ValueHint
    {
        get
        {
            if (prices.Updated == null) return "No prices yet. If the website can't be reached, the app tries again in an hour.";
            int withoutPrice = queue.Games.Where(g => prices.ValueOf(g.AppId, 1) == null).Sum(g => g.DropsRemaining);
            string hint = $"About what you would get for the cards left, after Steam's fees. Prices from {prices.Updated.Value.LocalDateTime:g}.";
            if (withoutPrice > 0) hint += $" {withoutPrice} cards have no price and aren't counted.";
            if (prices.IsRateMissing) hint += " In US dollars until there is an exchange rate; the app tries again in an hour.";
            else if (prices.ShownCurrency != Currency.Dollars)
                hint += $" In {prices.ShownCurrency}, at rates by ExchangeRate-API from {prices.RatesUpdated.LocalDateTime:g}.";
            return hint;
        }
    }

    public IReadOnlyList<DayBar> Days { get; private set; } = [];
    public IReadOnlyList<DropRow> Latest { get; private set; } = [];
    public bool HasDrops => stats.Total > 0;
    public string TotalText
    {
        get
        {
            if (stats.Since == null) return "No cards yet. They show up here when they drop.";
            string text = $"{Count(stats.LastWeek, "card")} in the last 7 days, {stats.Total} since {DayBar.Format(stats.Since.Value.LocalDateTime)} {stats.Since.Value.LocalDateTime.Year}";
            long worth = Idler.History.Records.Sum(r => (long)(prices.ValueOf(r.AppId, r.Cards) ?? 0));
            return ShowValues && worth > 0 ? $"{text}, worth about {prices.Format(worth)}" : text;
        }
    }

    private void UpdateStats()
    {
        IReadOnlyList<DropRecord> records = Idler.History.Records;
        stats = new DropStats(records, Idler.History.WaitingMinutes, DateTimeOffset.Now);
        // The chart is only built again when it would look different, so a hint that is open stays open.
        var now = (records.Count, DateTime.Today, ShowValues ? prices.ShownCurrency : null, prices.Updated);
        if (now == statsShown) return;
        statsShown = now;

        int[] cards = DropStats.CardsPerDay(records, 14, DateTimeOffset.Now);
        int most = Math.Max(1, cards.Max()), best = Array.LastIndexOf(cards, most);
        Days = cards.Select((count, i) => new DayBar(DateTime.Today.AddDays(i - cards.Length + 1), count, most, i == best || i == cards.Length - 1)).ToList();
        Latest = records.Reverse().Take(20).Select(r => new DropRow(r,
            !ShowValues ? "" : prices.ValueOf(r.AppId, r.Cards) is int cents ? prices.Format(cents) : "-", pictures)).ToList();
    }

    // ---- The list

    /// <summary>The selected games, in list order.</summary>
    private List<CardGame> SelectedGames => queue.Games.Where(g => selectedIds.Contains(g.AppId)).ToList();

    public bool HasSelection => OnGames && selectedIds.Count > 0;
    public bool ShowToolbar => OnGames && !HasSelection;
    public bool SignedIn => Idler.Account != null;
    public string SelectedText => $"{selectedIds.Count} selected";
    public string ExcludeText => GetExcludeAction(SelectedGames);
    public bool CanChangeSelected => Ready && selectedIds.Count > 0;
    public bool CanIdleNow => Ready && SelectedGames is [CardGame game] && queue.CanSwitchTo(game);

    /// <summary>An automatic order can't be changed by hand.</summary>
    private bool IsOwnOrder => preferences.Sort == GameOrder.Own;
    public bool CanIdleNext => CanChangeSelected && IsOwnOrder && !SelectedGames.SequenceEqual(queue.Games.Take(selectedIds.Count));

    /// <summary>While searching, a move past hidden games would look like nothing happened.</summary>
    public bool CanDragRows => IsOwnOrder && !IsSearching;

    /// <summary>The window tells which rows are selected.</summary>
    public void Select(IEnumerable<GameRow> rows)
    {
        if (syncing) return;
        selectedIds = rows.Select(r => r.AppId).ToHashSet();
        Refresh();
    }

    public void Update()
    {
        if (disposed) return;
        List<CardGame> wanted = queue.Games.Where(g => GameSearch.Matches(g.Name, search)).ToList();
        HashSet<uint> selected = selectedIds;
        syncing = true;
        bool moved = SyncRows(wanted);
        syncing = false;
        if (moved)
        {
            // Moving a row makes the list forget that it was selected.
            List<int> indexes = Enumerable.Range(0, Rows.Count).Where(i => selected.Contains(Rows[i].AppId)).ToList();
            selectedIds = indexes.Select(i => Rows[i].AppId).ToHashSet();
            SelectionLost?.Invoke(indexes);
        }
        for (int i = 0; i < wanted.Count; i++) Rows[i].Update(wanted[i], DescribeState(wanted[i]), GetValue(wanted[i]), queue.IsExcluded(wanted[i]) || queue.IsHeld(wanted[i]));
        UpdateStats();
        Refresh();
    }

    /// <summary>Makes the rows match with as few changes as possible, so the scroll position stays. True if any moved.</summary>
    private bool SyncRows(List<CardGame> wanted)
    {
        bool changed = false;
        for (int i = 0; i < wanted.Count; i++)
        {
            uint id = wanted[i].AppId;
            if (i < Rows.Count && Rows[i].AppId == id) continue;
            changed = true;
            int from = i + 1;
            while (from < Rows.Count && Rows[from].AppId != id) from++;
            if (from < Rows.Count) Rows.Move(from, i);
            else Rows.Insert(i, new GameRow(id, pictures));
        }
        while (Rows.Count > wanted.Count)
        {
            changed = true;
            Rows.RemoveAt(Rows.Count - 1);
        }
        return changed;
    }

    private string GetValue(CardGame game) =>
        !ShowValues ? "" : prices.ValueOf(game.AppId, game.DropsRemaining) is int cents ? prices.Format(cents) : "-";

    private string DescribeState(CardGame game) =>
        queue.IsActive(game)
            ? (queue.State != QueueState.Running ? "Paused" : Idler.RetryAt != null ? "Waiting for Steam" : queue.IsWarmingUp ? "Warming up" : "Idling")
            : game.DropsRemaining == 0 ? "Done"
            : queue.IsExcluded(game) ? "Excluded"
            : queue.IsHeld(game) ? "Under 2 hours"
            : queue.IsSkipped(game) ? "Skipped" : "";

    // ---- What the buttons do

    public Task StartOrPauseAsync() => Idler.RunAsync(Idler.StartOrPauseAsync);
    public Task SkipAsync() => Idler.RunAsync(() => Idler.SkipAsync(SkipTargets));
    public Task RefreshAsync() => Idler.RunAsync(Idler.LoadGamesAsync);

    /// <summary>The single game, or the selected ones when several are warming up.</summary>
    private List<CardGame> SkipTargets => queue.Current != null ? [queue.Current] : SelectedGames.Where(queue.IsActive).ToList();

    public Task IdleNowAsync() => Idler.RunWhenFreeAsync(async () =>
    {
        if (SelectedGames is [CardGame game]) await Idler.IdleNowAsync(game);
    });

    public Task IdleNextAsync() => MoveAsync(queue.MoveToTop);
    public Task MoveSelectedAsync(int offset) => IsSearching ? Task.CompletedTask : MoveAsync(games => queue.Move(games, offset));

    private Task MoveAsync(Action<List<CardGame>> move) => Idler.RunWhenFreeAsync(() =>
    {
        List<CardGame> games = SelectedGames;
        if (games.Count == 0 || !IsOwnOrder) return Task.CompletedTask;
        move(games);
        SaveOrder();
        return Task.CompletedTask;
    });

    /// <summary>Puts a dragged row where another one is. Call SaveOrder at the end of the drag.</summary>
    public void MoveRow(uint appId, uint target)
    {
        if (!CanDragRows || Idler.IsBusy) return;
        CardGame game = queue.Games.FirstOrDefault(g => g.AppId == appId), other = queue.Games.FirstOrDefault(g => g.AppId == target);
        if (game == null || other == null || game == other) return;
        queue.Move(game, queue.Games.IndexOf(other) - queue.Games.IndexOf(game));
        Update();
    }

    public void SaveOrder()
    {
        preferences.UpdateFrom(queue);
        Idler.SavePreferences();
    }

    /// <summary>What the Exclude button does to these games; a mixed selection is excluded.</summary>
    private string GetExcludeAction(List<CardGame> games) =>
        games.Count > 0 && games.All(queue.IsExcluded) ? "Include"
        : games.Count > 0 && games.All(g => queue.IsHeld(g) && !queue.IsExcluded(g)) ? "Allow"
        : "Exclude";

    public Task ChangeExcludedAsync() => ChangeExcludedAsync(ExcludeText);

    private Task ChangeExcludedAsync(string action) => Idler.RunWhenFreeAsync(async () =>
    {
        List<CardGame> games = SelectedGames;
        if (games.Count == 0) return;
        bool wasActive = games.Any(queue.IsActive);
        foreach (CardGame game in games)
        {
            if (action == "Allow" && !queue.IsExcluded(game)) queue.Allow(game);
            else if (action != "Allow") queue.SetExcluded(game, action == "Exclude");
        }
        SaveOrder();
        if (wasActive) await Idler.ApplyQueueAsync();
    });

    /// <summary>What a right-click offers for the selected games. A null entry is a line.</summary>
    public List<(string Text, Func<Task> Action, string Url)?> GetMenu()
    {
        var menu = new List<(string, Func<Task>, string)?>();
        List<CardGame> games = SelectedGames;
        if (Idler.IsBusy || SigningIn || games.Count == 0) return menu;

        void Add(string text, int count, Func<Task> action)
        {
            if (count > 0) menu.Add((count > 1 ? $"{text} ({count})" : text, action, null));
        }
        void AddLink(string text, string url) => menu.Add((text, null, url));

        Add("Idle now", CanIdleNow ? 1 : 0, IdleNowAsync);
        Add("Idle next", CanIdleNext ? 1 : 0, IdleNextAsync);
        if (menu.Count > 0) menu.Add(null);
        Add("Exclude", games.Count(g => !queue.IsExcluded(g)), () => ChangeExcludedAsync("Exclude"));
        Add("Include", games.Count(queue.IsExcluded), () => ChangeExcludedAsync("Include"));
        Add("Allow", games.Count(g => queue.IsHeld(g) && !queue.IsExcluded(g)), () => ChangeExcludedAsync("Allow"));
        menu.Add(null);
        if (games.Count == 1)
        {
            AddLink("Open store page", SteamPages.Store(games[0].AppId));
            AddLink("Open card page", SteamPages.Cards(games[0].AppId));
        }
        AddLink("Open my inventory", SteamPages.Inventory);
        return menu;
    }

    public int Order
    {
        get => (int)preferences.Sort;
        set
        {
            if (value < 0 || value == (int)preferences.Sort) return;
            _ = Idler.RunWhenFreeAsync(() =>
            {
                preferences.Sort = (GameOrder)value;
                queue.Configure(preferences);
                Idler.SavePreferences();
                return Task.CompletedTask;
            });
        }
    }

    // ---- The account

    /// <summary>Signs in, or cancels that.</summary>
    public Task SignInAsync() => Idler.RunAsync(() =>
    {
        Idler.StopConnecting();
        Idler.SigningIn = !Idler.SigningIn;
        if (Idler.SigningIn)
        {
            page = Page.Games;
            Idler.Status = "Opening Steam's page...";
            browser.ShowSignIn();
        }
        else Idler.Status = "Sign-in cancelled.";
        return Task.CompletedTask;
    });

    public Task SignOutAsync() => Idler.RunAsync(() =>
    {
        Idler.StopConnecting();
        Idler.SignOut();
        prices.ForgetCurrency();
        page = Page.Games;
        return Task.CompletedTask;
    });

    private async Task OnPageLoadedAsync()
    {
        if (!Idler.SigningIn) return;
        Idler.Status = "Sign in on Steam's page: " + browser.Host;
        // Idling carries on meanwhile, so a page can finish loading while something else is running.
        await Idler.RunWhenFreeAsync(async () =>
        {
            if (!Idler.SigningIn) return;
            ulong? id = BadgeParser.GetSignedInSteamId(await browser.ReadCurrentPageAsync());
            if (id == null) return;
            if (Idler.Account != id) prices.ForgetCurrency();
            Idler.SetAccount(id.Value);
            Idler.SigningIn = false;
            Update();
            await Idler.LoadGamesAsync();
        });
    }

    // ---- Settings

    /// <summary>Changes are used after a short pause, so typing "12" doesn't start one game first.</summary>
    private async Task OnSettingsEditedAsync()
    {
        settingsDelay?.Cancel();
        var delay = settingsDelay = new CancellationTokenSource();
        try
        {
            await Task.Delay(SettingsDelay, delay.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await Idler.RunWhenFreeAsync(async () =>
        {
            settingsDelay = null;
            Settings.ApplyTo(preferences);
            prices.Choice = preferences.Currency;
            await Idler.ApplySettingsAsync();
            // Last, so a refusal by Windows is shown and doesn't stop the other settings.
            try
            {
                if (Settings.StartWithWindows != StartsWithWindows()) SetStartWithWindows(Settings.StartWithWindows);
            }
            finally
            {
                if (settingsDelay == null) Settings.Read(preferences, StartsWithWindows());
            }
        });
        await UpdatePricesAsync();
    }

    public void Dispose()
    {
        if (disposed) return;
        if (settingsDelay != null)
        {
            settingsDelay.Cancel();
            Settings.ApplyTo(preferences); // changed just before exiting
            Idler.SavePreferences();
        }
        disposed = true;
        Idler.Dispose();
    }
}

/// <summary>One bar of the chart.</summary>
public sealed record DayBar(DateTime Date, int Cards, int Most, bool Labelled)
{
    public static string Format(DateTime date) => date.ToString("d MMM", CultureInfo.InvariantCulture);
    public double Height => 120.0 * Cards / Most;
    public string Number => Labelled && Cards > 0 ? Cards.ToString() : "";
    public string DateText => Date == DateTime.Today ? "Today" : (DateTime.Today - Date).Days % 3 == 0 ? Format(Date) : "";
    public string Tip => $"{Format(Date)}: {Cards} {(Cards == 1 ? "card" : "cards")}";
}

/// <summary>One line of the latest cards.</summary>
public sealed class DropRow(DropRecord record, string value, GamePictures pictures)
{
    public GameTile Tile { get; } = new(record.AppId, record.Name, pictures);
    public string Name => Title(record);
    public string Value => value;
    public string When => FormatTime(record);

    public static string Title(DropRecord record) => record.Cards > 1 ? $"{record.Name} ({record.Cards} cards)" : record.Name;

    public static string FormatTime(DropRecord record)
    {
        DateTime time = record.Time.LocalDateTime;
        string day = time.Date == DateTime.Today ? "Today" : time.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : DayBar.Format(time);
        return $"{day}, {time:t}";
    }
}
