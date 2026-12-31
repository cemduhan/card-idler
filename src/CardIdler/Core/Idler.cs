using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CardIdler.Core;

/// <summary>
/// Runs the idling: loads the games, idles what the queue chooses, checks for drops, waits for Steam
/// and pauses while the user plays. Has no window code; the window shows its state and calls TickAsync
/// every few seconds. Everything runs on one thread.
/// </summary>
public sealed class Idler : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private const string PlayingHint = "Idling resumes by itself within 15 seconds after the game has fully closed.";

    private readonly Preferences preferences;
    private readonly string preferencesPath;
    private readonly ICardSite site;
    private readonly IIdleRunner runner;
    private readonly ISteam steam;
    private readonly TimeProvider time;

    private string status = "";
    private bool disposed;
    private bool loaded;
    private DateTime? connectAt; // when to try loading the games again after a failed start
    private int connectFailures;
    private DateTime lastCheckAlert;

    private DateTime? outageStart;
    private bool outageNotified;
    private int startFailures;
    private int? steamProcessId;
    private Func<string> countdownText; // builds the status text that shows the time left
    private string countdownShown;
    private DateTime lastTick;
    private int quietTicks;
    private readonly HashSet<uint> playAnyway = []; // games the user chose to keep idling alongside

    public Idler(Preferences preferences, string preferencesPath, DropHistory history, ICardSite site, IIdleRunner runner, ISteam steam, TimeProvider time = null)
    {
        this.preferences = preferences;
        this.preferencesPath = preferencesPath;
        this.site = site;
        this.runner = runner;
        this.steam = steam;
        this.time = time ?? TimeProvider.System;
        History = history;
    }

    /// <summary>Something other than the status text may have changed.</summary>
    public event Action Changed;
    public event Action StatusChanged;
    public event Action<Notice> Noticed;

    /// <summary>An action failed; the message is also the status text.</summary>
    public event Action<string> Failed;

    public IdleQueue Queue { get; } = new();
    public DropHistory History { get; }

    /// <summary>The account signed in to Steam's website.</summary>
    public ulong? Account { get; private set; }

    /// <summary>Steam's website signed us out; idling can carry on meanwhile.</summary>
    public bool SessionExpired { get; private set; }

    public bool IsBusy { get; private set; }

    /// <summary>The user is on the sign-in page, so the website can't be used for anything else.</summary>
    public bool SigningIn { get; set; }

    /// <summary>Idling should resume once the games have loaded, because Windows started the app.</summary>
    public bool CarryOnWhenLoaded { get; set; }

    /// <summary>When starting is tried again. While Steam is unavailable the queue stays Running.</summary>
    public DateTime? RetryAt { get; private set; }
    public DateTime NextCheck { get; private set; }

    /// <summary>Name of the real game that idling is waiting for.</summary>
    public string PausedForGame { get; private set; }

    /// <summary>What the user can't already see from the state: progress, trouble and hints. Often empty.</summary>
    public string Status
    {
        get => status;
        set
        {
            status = value;
            StatusChanged?.Invoke();
        }
    }

    public string WarmUpTimeLeft
    {
        get
        {
            var left = TimeSpan.FromHours(Queue.WarmUpHoursLeft);
            return $"{(int)left.TotalHours} h {left.Minutes} min";
        }
    }

    private bool IsStalled => Queue.Current?.HoursWithoutDrop >= preferences.StallHours;

    private DateTime Now => time.GetLocalNow().DateTime;
    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public string TimeUntil(DateTime? moment) => Countdown.Format((moment ?? Now) - Now);

    /// <summary>Runs one action at a time and shows any failure in the status text.</summary>
    public async Task RunAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        RaiseChanged();
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            if (!disposed)
            {
                Status = ex.Message;
                Failed?.Invoke(ex.Message);
            }
        }
        finally
        {
            IsBusy = false;
            if (!disposed) RaiseChanged();
        }
    }

    /// <summary>Like RunAsync, but waits for the current action instead of giving up.</summary>
    public async Task RunWhenFreeAsync(Func<Task> action)
    {
        while (IsBusy && !disposed) await Task.Delay(100);
        if (!disposed) await RunAsync(action);
    }

    private void RaiseChanged()
    {
        RememberIdling();
        Changed?.Invoke();
    }

    public void SavePreferences()
    {
        try
        {
            preferences.Save(preferencesPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Your order and excludes could not be saved: " + ex.Message;
        }
    }

    /// <summary>Loads the games at the start. Keeps trying, because Windows may start the app before the internet works.</summary>
    public async Task ConnectAsync()
    {
        try
        {
            connectAt = null;
            Account = await site.GetSignedInSteamIdAsync();
            if (Account != null)
            {
                await LoadGamesAsync();
                return;
            }
            Status = "Sign in to Steam to see your card drops.";
            if (CarryOnWhenLoaded && ShouldCarryOn)
                Notify("Sign in to Steam", "Open Card Idler and sign in to start idling.", warning: true);
        }
        catch (InvalidOperationException ex) when (!loaded && ex is not SignedOutException)
        {
            connectAt = Now.AddMinutes(1);
            ShowCountdown(() => $"{ex.Message} Trying again in {TimeUntil(connectAt)}.");
            if (++connectFailures == 5)
                Noticed?.Invoke(new Notice("Card Idler can't load your games yet", ex.Message + " It keeps trying.", Warning: true, OnlyWhenHidden: true));
        }
    }

    public void StopConnecting() => connectAt = null;

    public async Task SignOutAsync()
    {
        StopIdling();
        Queue.Pause();
        await site.SignOutAsync(); // when this fails, the user is still signed in and sees why
        Queue.Clear();
        UpdateHistory(History.ForgetAll);
        Account = null;
        Status = "Signed out.";
    }

    /// <summary>Takes in who has just signed in. Another account's games and counts are dropped first.</summary>
    public void SetAccount(ulong id)
    {
        if (Account != null && Account != id)
        {
            StopIdling();
            Queue.Clear();
        }
        if (Account != id) UpdateHistory(History.ForgetAll); // possibly someone else's games
        Account = id;
    }

    public async Task LoadGamesAsync()
    {
        List<CardGame> games;
        try
        {
            games = await site.GetGamesAsync(new Messages<string>(text => Status = text));
        }
        catch (SignedOutException)
        {
            SessionExpired = true;
            throw;
        }
        // Only touch the list once the new one has loaded completely.
        SessionExpired = false;
        uint? watched = Queue.State == QueueState.Running && RetryAt == null ? Queue.Current?.AppId : null;
        Queue.Update(games, preferences);
        connectAt = null;
        if (CarryOnWhenLoaded) CarryOn();
        loaded = true;
        UpdateHistory(() =>
        {
            foreach (CardGame game in games) History.Update(game.AppId, game.Name, game.DropsRemaining, game.AppId == watched, time.GetLocalNow());
        });
        if (Queue.State != QueueState.Stopped) await ApplyQueueAsync();
        else
        {
            runner.StopAll();
            Status = Queue.Games.Count == 0 ? "No games with card drops left." : "";
        }
        await CheckMissingGamesAsync(games, watched);
    }

    private bool ShouldCarryOn => preferences.WasIdling || preferences.AlwaysStartIdling;

    /// <summary>Starts again after Windows did, with the same game as before when possible.</summary>
    private void CarryOn()
    {
        CarryOnWhenLoaded = false;
        if (!ShouldCarryOn) return;
        CardGame last = Queue.Games.FirstOrDefault(g => g.AppId == preferences.LastGame);
        if (last != null && Queue.CanSwitchTo(last)) Queue.SwitchTo(last);
        else Queue.Start();
    }

    /// <summary>Saves whether it is idling, and what, so it can carry on after a restart or a crash.</summary>
    private void RememberIdling()
    {
        if (!loaded) return;
        bool idling = Queue.State == QueueState.Running || PausedForGame != null;
        // Pausing, or opening the app without starting, keeps the last game. Signing out forgets it.
        uint game = Queue.State != QueueState.Stopped ? Queue.Current?.AppId ?? 0 : Account != null ? preferences.LastGame : 0;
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
            foreach (uint appId in History.KnownGames.Except(games.Select(g => g.AppId)).Take(10))
            {
                try
                {
                    int? left = await site.GetDropsRemainingAsync(appId);
                    UpdateHistory(() =>
                    {
                        if (left == null) History.Forget(appId);
                        else History.Update(appId, null, left.Value, appId == watched, time.GetLocalNow());
                    });
                }
                catch (InvalidOperationException)
                {
                    break; // the website is having trouble; the next load tries again
                }
            }
        }
        UpdateHistory(History.Save);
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
            if (!disposed) Status = "The drop history could not be saved: " + ex.Message;
        }
    }

    public async Task StartOrPauseAsync()
    {
        if (Queue.State == QueueState.Running)
        {
            Queue.Pause();
            runner.StopAll();
            ClearOutage();
            Status = "";
            return;
        }
        PlayAlongside();
        Queue.Start();
        await ApplyQueueAsync();
    }

    public async Task SkipAsync(List<CardGame> games)
    {
        if (games.Count == 0) return;
        foreach (CardGame game in games) Queue.Skip(game);
        await ApplyQueueAsync();
    }

    public async Task IdleNowAsync(CardGame game)
    {
        if (!Queue.CanSwitchTo(game)) return;
        PlayAlongside();
        Queue.SwitchTo(game);
        await ApplyQueueAsync();
    }

    /// <summary>Resuming by hand while a game is open means: idle anyway until that game closes.</summary>
    private void PlayAlongside()
    {
        if (PausedForGame != null) playAnyway.UnionWith(GetGamesBeingPlayed().Select(g => g.AppId));
        PausedForGame = null;
    }

    /// <summary>Saves changed preferences and puts them to use.</summary>
    public async Task ApplySettingsAsync()
    {
        SavePreferences();
        Queue.Configure(preferences);
        if (Queue.State != QueueState.Stopped) await ApplyQueueAsync();
    }

    private void StopIdling()
    {
        runner.StopAll();
        PausedForGame = null;
        playAnyway.Clear();
        ClearOutage();
    }

    /// <summary>Makes the idle processes match the queue.</summary>
    public async Task ApplyQueueAsync()
    {
        if (Queue.State != QueueState.Running)
        {
            runner.StopAll();
            Status = PausedForGame != null ? PlayingHint : "";
            return;
        }
        // Check Steam first: while it's closed, its record of running games can be out of date.
        if (GetSteamProblem() is string problem)
        {
            WaitForSteam(problem);
            return;
        }
        if (steam.ActiveSteamId != Account)
        {
            // Waiting can't fix this one, so stop and tell the user.
            Queue.Pause();
            runner.StopAll();
            ClearOutage();
            throw new InvalidOperationException("Steam and Card Idler use different accounts. Sign in to the same one in both, then press Resume.");
        }
        if (PauseIfPlaying()) return;

        try
        {
            steamProcessId = steam.ProcessId;
            List<uint> refused;
            do
            {
                uint[] appIds = Queue.Active.Select(g => g.AppId).ToArray();
                refused = await runner.SetGamesAsync(appIds, new Messages<int>(count =>
                {
                    if (appIds.Length > 1) Status = $"Starting games: {count} of {appIds.Length}...";
                }));
                foreach (uint appId in refused) Queue.PassOver(appId); // others take their places
            }
            while (refused.Count > 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // If one game keeps failing, let the others have a turn. The user's order stays as it is.
            if (++startFailures % 3 == 0 && ex is GameStartException failure) Queue.PassOver(failure.AppId);
            WaitForSteam(ex.Message);
            return;
        }
        ClearOutage();
        Queue.ClearPassedOver();
        lastTick = UtcNow;
        ScheduleCheck();
    }

    private string GetSteamProblem() =>
        steam.ProcessId == null ? "Steam is closed."
        : steam.ActiveSteamId == null ? "Steam isn't signed in."
        : null;

    /// <summary>Stops the idle processes and tries again in a minute, until it works or the user pauses.</summary>
    private void WaitForSteam(string problem)
    {
        runner.StopAll();
        outageStart ??= Now;
        RetryAt = Now.AddMinutes(1);
        Status = problem;

        // Steam often restarts to update; only speak up when it isn't sorting itself out.
        if (outageNotified || Now - outageStart < TimeSpan.FromMinutes(5)) return;
        outageNotified = true;
        Notify("Idling is waiting for Steam", problem + " It continues by itself once Steam is ready.", warning: true);
    }

    private void ClearOutage()
    {
        RetryAt = null;
        outageStart = null;
        outageNotified = false;
        startFailures = 0;
    }

    private List<(uint AppId, string Name)> GetGamesBeingPlayed() =>
        steam.GetRunningGames().Where(g => !runner.IsOurs(g.AppId)).ToList();

    /// <summary>Pauses, to resume by itself later, when the user is playing a real game.</summary>
    private bool PauseIfPlaying()
    {
        List<(uint AppId, string Name)> playing = GetGamesBeingPlayed();
        playAnyway.IntersectWith(playing.Select(g => g.AppId)); // forget games that have closed
        playing.RemoveAll(g => playAnyway.Contains(g.AppId));
        if (!preferences.PauseWhilePlaying || playing.Count == 0) return false;

        Queue.Pause();
        runner.StopAll();
        ClearOutage();
        PausedForGame = playing[0].Name;
        quietTicks = 0;
        Status = PlayingHint;
        return true;
    }

    /// <summary>Resumes once no game has been open for two checks in a row.</summary>
    private async Task ResumeAfterPlayingAsync()
    {
        if (steam.ProcessId == null) return;
        quietTicks = preferences.PauseWhilePlaying && GetGamesBeingPlayed().Count > 0 ? 0 : quietTicks + 1;
        if (quietTicks < 2) return;
        await RunAsync(async () =>
        {
            PausedForGame = null;
            Queue.Start();
            await ApplyQueueAsync();
        });
    }

    private void ScheduleCheck()
    {
        NextCheck = Now + CheckInterval;
        Status = "";
    }

    private void ShowCountdown(Func<string> text)
    {
        countdownText = text;
        Status = countdownShown = text();
    }

    /// <summary>Updates the time left, unless another message has taken its place.</summary>
    private void UpdateCountdown()
    {
        if (countdownText != null && status == countdownShown) ShowCountdown(countdownText);
    }

    /// <summary>Called every few seconds: notices changes in Steam, counts time and checks for drops when due.</summary>
    public async Task TickAsync()
    {
        if (IsBusy) return;
        UpdateCountdown();
        if (connectAt != null)
        {
            if (Now >= connectAt && !SigningIn) await RunAsync(ConnectAsync);
            return;
        }
        if (PausedForGame != null)
        {
            await ResumeAfterPlayingAsync();
            return;
        }
        if (Queue.State != QueueState.Running) return;
        if (RetryAt != null)
        {
            if (Now >= RetryAt) await RunAsync(ApplyQueueAsync);
            return;
        }
        string problem = GetSteamProblem()
            ?? (steam.ProcessId != steamProcessId ? "Steam restarted."
                : !runner.AllAlive ? "An idled game was stopped." : null);
        if (problem != null)
        {
            WaitForSteam(problem);
            RaiseChanged();
            return;
        }
        if (steam.ActiveSteamId != Account)
        {
            await RunAsync(ApplyQueueAsync); // stops and explains
            return;
        }
        if (PauseIfPlaying())
        {
            RaiseChanged();
            return;
        }

        // Cap the step so time the PC spent asleep isn't counted as playtime.
        TimeSpan elapsed = UtcNow - lastTick;
        lastTick = UtcNow;
        bool wasWarmingUp = Queue.IsWarmingUp;
        if (elapsed > TimeSpan.FromSeconds(30)) elapsed = TimeSpan.FromSeconds(30);
        if (Queue.Current != null) History.AddIdleTime(Queue.Current.AppId, elapsed);
        bool changed = Queue.AddPlaytime(elapsed);
        if (changed)
        {
            if (wasWarmingUp && !Queue.IsWarmingUp && Queue.Current != null)
                Notify("Warm-up is done", $"Now collecting cards from {Queue.Current.Name}.");
            await RunAsync(ApplyQueueAsync);
        }
        else if (Queue.IsWarmingUp) RaiseChanged();
        else if (SigningIn)
        {
            // The browser is showing the sign-in page, so drops can't be checked, but one game shouldn't idle forever.
            if (IsStalled) await RunAsync(async () => await MoveOnIfStalledAsync());
            else RaiseChanged();
        }
        else if (Now >= NextCheck) await RunAsync(CheckDropsAsync);
        else RaiseChanged();
    }

    private async Task CheckDropsAsync()
    {
        CardGame game = Queue.Current;
        int? drops = null;
        string problem = "the drop count could not be read.";
        try
        {
            drops = await site.GetDropsRemainingAsync(game.AppId);
        }
        catch (InvalidOperationException ex)
        {
            SessionExpired = ex is SignedOutException;
            problem = ex.Message;
        }

        if (drops != null)
        {
            SessionExpired = false;
            lastCheckAlert = default;
            Queue.UpdateDrops(game.AppId, drops);
            UpdateHistory(() =>
            {
                History.Update(game.AppId, game.Name, drops.Value, true, time.GetLocalNow());
                History.Save();
            });
        }

        // Also when the count is unknown, so an expired sign-in can't leave one game idling forever.
        if (await MoveOnIfStalledAsync()) return;

        if (drops == null)
        {
            // A website hiccup shouldn't stop idling; keep going and retry at the next check.
            NextCheck = Now + CheckInterval;
            Status = "The last check failed: " + problem;
            if (Now - lastCheckAlert < TimeSpan.FromHours(1)) return; // remind hourly, not every check
            lastCheckAlert = Now;
            Notify(SessionExpired ? "Sign in to Steam again" : "Could not check card drops", $"Still idling {game.Name}, but the check failed: {problem}", warning: true);
            return;
        }
        if (Queue.Current == game)
        {
            ScheduleCheck();
            return;
        }
        Notify(game.Name + " is done", Queue.IsWarmingUp ? "Next: warming up more games."
            : Queue.Current == null ? "Nothing left to idle." : $"Next: {Queue.Current.Name}.");
        await ApplyQueueAsync();
    }

    /// <summary>Moves the current game to the end when it hasn't dropped a card for too long. True if another game took over.</summary>
    private async Task<bool> MoveOnIfStalledAsync()
    {
        if (!IsStalled) return false;
        CardGame game = Queue.Current;
        Queue.Postpone();
        preferences.UpdateFrom(Queue);
        SavePreferences();
        if (Queue.Current == game) return false; // the only game left carries on
        Notify($"No cards from {game.Name}", $"Nothing for {preferences.StallHours:0.#} hours, so it moved to the end of the list.");
        await ApplyQueueAsync();
        return true;
    }

    private void Notify(string title, string text, bool warning = false) => Noticed?.Invoke(new Notice(title, text, warning));

    /// <summary>Shows progress at once. Progress&lt;T&gt; can deliver the last message after newer text.</summary>
    private sealed class Messages<T>(Action<T> show) : IProgress<T>
    {
        public void Report(T value) => show(value);
    }

    /// <summary>Saves the history and stops every idle process.</summary>
    public void Dispose()
    {
        if (disposed) return;
        UpdateHistory(History.Save);
        disposed = true;
        runner.Dispose();
    }
}
