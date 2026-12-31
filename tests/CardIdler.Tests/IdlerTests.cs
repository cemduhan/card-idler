using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CardIdler.Core;

/// <summary>Runs the idling logic with stand-ins for Steam, its website, the idle processes and the clock.</summary>
internal static class IdlerTests
{
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FakeSteam : ISteam
    {
        public int? ProcessId { get; set; } = 100;
        public ulong? ActiveSteamId { get; set; } = 7;
        public List<(uint AppId, string Name)> Running = new();
        public List<(uint AppId, string Name)> GetRunningGames() => Running.ToList();
    }

    private sealed class FakeRunner : IIdleRunner
    {
        public List<uint> Games = new();
        public HashSet<uint> Refuse = new(), Fail = new();
        public bool AllAlive { get; set; } = true;
        public bool IsOurs(uint appId) => Games.Contains(appId);
        public void StopAll() => Games.Clear();
        public void Dispose() => StopAll();

        public Task<List<uint>> SetGamesAsync(IReadOnlyCollection<uint> appIds, IProgress<int> progress)
        {
            AllAlive = true;
            foreach (uint id in appIds.Where(Fail.Contains))
            {
                Games.Clear();
                throw new GameStartException(id, "Steam did not respond.", refused: false);
            }
            Games = appIds.Where(id => !Refuse.Contains(id)).ToList();
            progress.Report(Games.Count);
            return Task.FromResult(appIds.Where(Refuse.Contains).ToList());
        }
    }

    private sealed class FakeSite : ICardSite
    {
        public List<(uint AppId, int Drops, double Hours)> Games = new();
        public Exception Problem;
        public ulong? Account = 7;
        private void Check() { if (Problem != null) throw Problem; }
        public Task<ulong?> GetSignedInSteamIdAsync() { Check(); return Task.FromResult(Account); }
        public Task<List<CardGame>> GetGamesAsync(IProgress<string> progress)
        {
            progress.Report("Reading badges...");
            Check();
            return Task.FromResult(Games.Where(g => g.Drops > 0).Select(g =>
                new CardGame { AppId = g.AppId, Name = "Game " + g.AppId, DropsRemaining = g.Drops, HoursPlayed = g.Hours }).ToList());
        }
        public Task<int?> GetDropsRemainingAsync(uint appId)
        {
            Check();
            return Task.FromResult(Games.Where(g => g.AppId == appId).Select(g => (int?)g.Drops).FirstOrDefault());
        }
        public Task SignOutAsync() { Check(); Account = null; return Task.CompletedTask; }
        public void Set(uint appId, int drops) => Games = Games.Select(g => g.AppId == appId ? (appId, drops, g.Hours) : g).ToList();
    }

    /// <summary>One run of the app. Several can share a folder, like restarts.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly FakeTime Time = new();
        public readonly FakeSteam Steam = new();
        public readonly FakeRunner Runner = new();
        public readonly FakeSite Site = new();
        public readonly Preferences Preferences;
        public readonly DropHistory History;
        public readonly Idler Idler;
        public readonly List<string> Notices = new(), Failures = new();

        public Rig(string folder, params (uint, int, double)[] games)
        {
            string path = Path.Combine(folder, "settings.json");
            Site.Games = games.ToList();
            Preferences = Preferences.Load(path);
            History = new DropHistory(folder);
            Idler = new Idler(Preferences, path, History, Site, Runner, Steam, Time);
            Idler.Noticed += n => Notices.Add(n.Title);
            Idler.Failed += Failures.Add;
        }

        public string Running => string.Join(",", Runner.Games);
        public void Connect() => Run(Idler.ConnectAsync);
        public void StartOrPause() => Run(Idler.StartOrPauseAsync);
        public void Run(Func<Task> action) => Idler.RunAsync(action).GetAwaiter().GetResult();
        public void Tick(int seconds = 5)
        {
            Time.Now = Time.Now.AddSeconds(seconds);
            Idler.TickAsync().GetAwaiter().GetResult();
        }
        public void Idle(double minutes) { for (int i = 0; i < minutes * 3; i++) Tick(20); }
        public void Dispose() => Idler.Dispose();
    }

    private static void InFolder(Action<string> test)
    {
        string folder = Path.Combine(Path.GetTempPath(), "CardIdlerTests-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try { test(folder); }
        finally { Directory.Delete(folder, true); }
    }

    private static void Equal<T>(string name, T expected, T actual) => Tests.Equal("idler: " + name, expected, actual);

    public static void Run()
    {
        InFolder(CollectsCards);
        InFolder(WaitsForSteam);
        InFolder(StopsForAnotherAccount);
        InFolder(PausesWhilePlaying);
        InFolder(MovesOnWhenStalled);
        InFolder(WarmsUp);
        InFolder(HandlesGamesThatWontStart);
        InFolder(CarriesOnAfterRestart);
        InFolder(SurvivesWebsiteTrouble);
        InFolder(NoticesDropsBetweenRuns);
        InFolder(ForgetsTheAccountOnSignOut);
        InFolder(RunsOneActionAtATime);
    }

    private static void CollectsCards(string folder)
    {
        using var rig = new Rig(folder, (1, 2, 5), (2, 1, 5));
        rig.Connect();
        Equal("loaded", "2 ", rig.Idler.Queue.Games.Count + " " + rig.Idler.Status);
        rig.StartOrPause();
        Equal("idles one game", "1", rig.Running);
        Equal("the window already shows the rest", "10 min ", rig.Idler.TimeUntil(rig.Idler.NextCheck) + " " + rig.Idler.Status);
        rig.Idle(4);
        Equal("counts down", "6 min ", rig.Idler.TimeUntil(rig.Idler.NextCheck) + " " + rig.Idler.Status);
        rig.Site.Set(1, 1);
        rig.Idle(3);
        Equal("not checked early", 0, rig.History.Records.Count);
        rig.Idle(4);
        Equal("drop recorded", "1 True 10", string.Join(";", rig.History.Records.Select(r => $"{r.AppId} {r.Timed} {r.Minutes:0}")));
        rig.Idler.Status = "Something else.";
        rig.Tick();
        Equal("other messages stay", "Something else.", rig.Idler.Status);
        rig.Tick(8 * 3600);
        Equal("sleep isn't playtime", true, rig.Idler.Queue.Current.HoursPlayed < 5.5);
        rig.Site.Set(1, 0);
        rig.Idle(11);
        Equal("next game", "2", rig.Running);
        Equal("says so", "Game 1 is done", string.Join(";", rig.Notices));
        rig.StartOrPause();
        Equal("paused", "Paused  ", $"{rig.Idler.Queue.State} {rig.Running} {rig.Idler.Status}");
        rig.StartOrPause();
        rig.Site.Set(2, 0);
        rig.Idle(11);
        Equal("finished", "Stopped  ", $"{rig.Idler.Queue.State} {rig.Running} {rig.Idler.Status}");
    }

    private static void WaitsForSteam(string folder)
    {
        using var rig = new Rig(folder, (1, 2, 5));
        rig.Connect();
        rig.StartOrPause();
        rig.Steam.ProcessId = null;
        rig.Tick();
        Equal("stops when Steam closes", " 1 min Steam is closed.", $"{rig.Running} {rig.Idler.TimeUntil(rig.Idler.RetryAt)} {rig.Idler.Status}");
        rig.Idle(4);
        Equal("quiet at first", 0, rig.Notices.Count);
        rig.Idle(12);
        Equal("one notice", "Idling is waiting for Steam", string.Join(";", rig.Notices));
        rig.Steam.ProcessId = 200;
        rig.Idle(1.4);
        Equal("carries on, message gone", "1 ", rig.Running + " " + rig.Idler.Status);
        rig.Steam.ProcessId = 300;
        rig.Tick();
        Equal("notices a restart", true, rig.Idler.Status.Contains("Steam restarted."));
        rig.Idle(1.4);
        rig.Runner.AllAlive = false;
        rig.Tick();
        Equal("notices a stopped game", true, rig.Idler.Status.Contains("An idled game was stopped."));
        rig.StartOrPause();
        rig.Idle(3);
        Equal("pausing ends the wait", "", rig.Running);
    }

    private static void StopsForAnotherAccount(string folder)
    {
        using var rig = new Rig(folder, (1, 2, 5));
        rig.Connect();
        rig.StartOrPause();
        rig.Steam.ActiveSteamId = 8;
        rig.Tick();
        Equal("another account", "Paused  1", $"{rig.Idler.Queue.State} {rig.Running} {rig.Failures.Count}");
    }

    private static void PausesWhilePlaying(string folder)
    {
        using var rig = new Rig(folder, (1, 2, 5));
        rig.Connect();
        rig.StartOrPause();
        rig.Steam.Running.Add((1, "Game 1"));
        rig.Tick();
        Equal("our own game isn't playing", "1", rig.Running);
        rig.Steam.Running.Add((99, "Real Game"));
        rig.Tick();
        Equal("pauses", " Real Game Idling resumes by itself within 15 seconds after the game has fully closed.", $"{rig.Running} {rig.Idler.PausedForGame} {rig.Idler.Status}");
        Equal("still counts as idling after a restart", true, Preferences.Load(Path.Combine(folder, "settings.json")).WasIdling);
        rig.Idle(60);
        Equal("stays paused while a long game is open", "", rig.Running);
        rig.Steam.Running.Clear();
        rig.Tick();
        Equal("waits for a second look", "", rig.Running);
        rig.Tick();
        Equal("resumes, message gone", "1  ", $"{rig.Running} {rig.Idler.PausedForGame} {rig.Idler.Status}");
        rig.Steam.Running.Add((99, "Real Game"));
        rig.Tick();
        rig.StartOrPause();
        rig.Tick();
        Equal("resumed by hand, it stays on", "1", rig.Running);
        rig.Steam.Running.Clear();
        rig.Tick();
        rig.Steam.Running.Add((99, "Real Game"));
        rig.Tick();
        Equal("until that game is opened again", "", rig.Running);
    }

    private static void MovesOnWhenStalled(string folder)
    {
        using var rig = new Rig(folder, (1, 1, 5), (2, 1, 5));
        rig.Connect();
        rig.StartOrPause();
        rig.Idle(4 * 60 - 5);
        Equal("not yet", "1", rig.Running);
        rig.Idle(16);
        Equal("moves on", "2", rig.Running);
        Equal("order saved", "2,1", string.Join(",", Preferences.Load(Path.Combine(folder, "settings.json")).Order));
        rig.Idler.SigningIn = true;
        rig.Idle(4 * 60 + 1);
        Equal("also while signing in", "1", rig.Running);
    }

    private static void WarmsUp(string folder)
    {
        using var rig = new Rig(folder, (1, 1, 2.9), (2, 1, 2.8), (3, 1, 9));
        rig.Preferences.WarmUp = true;
        rig.Connect();
        rig.StartOrPause();
        Equal("a group", "1,2", rig.Running);
        Equal("time left", "0 h 12 min ", rig.Idler.WarmUpTimeLeft + " " + rig.Idler.Status);
        rig.Idler.Status = "Something else.";
        rig.Tick();
        Equal("other messages stay during warm-up", "Something else.", rig.Idler.Status);
        rig.Idle(7);
        Equal("a warm game leaves", "2", rig.Running);
        rig.Idle(7);
        Equal("then cards", "1 Warm-up is done", rig.Running + " " + string.Join(";", rig.Notices));
    }

    private static void HandlesGamesThatWontStart(string folder)
    {
        using var rig = new Rig(folder, (1, 1, 0), (2, 1, 0), (3, 1, 0));
        rig.Preferences.WarmUp = true;
        rig.Preferences.WarmUpGames = 2;
        rig.Runner.Refuse.Add(1);
        rig.Connect();
        rig.StartOrPause();
        Equal("a refused game is replaced", "2,3", rig.Running);
        rig.Runner.Refuse.Clear();
        rig.Preferences.WarmUp = false;
        rig.Runner.Fail.Add(1);
        rig.Run(rig.Idler.ApplySettingsAsync);
        Equal("waits after a failure", "", rig.Running);
        rig.Idle(3);
        Equal("third failure gives another game a turn", "2", string.Join(",", rig.Idler.Queue.Active.Select(g => g.AppId)));
        rig.Idle(1.4);
        Equal("and it runs", "2", rig.Running);
        Equal("order stays", "1,2,3", string.Join(",", rig.Idler.Queue.Games.Select(g => g.AppId)));
    }

    private static void CarriesOnAfterRestart(string folder)
    {
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Connect();
            rig.Run(() => rig.Idler.IdleNowAsync(rig.Idler.Queue.Games[1]));
        }
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Connect();
            Equal("not by itself", "", rig.Running);
        }
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Connect();
            rig.Run(() => rig.Idler.IdleNowAsync(rig.Idler.Queue.Games[1]));
        }
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Idler.CarryOnWhenLoaded = true;
            rig.Site.Problem = new InvalidOperationException("No internet.");
            rig.Connect();
            Equal("keeps trying", "No internet. Trying again in 1 min.", rig.Idler.Status);
            rig.Site.Problem = null;
            rig.Idle(1.4);
            Equal("same game", "2", rig.Running);
            rig.StartOrPause();
            Equal("paused", "", rig.Running);
        }
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Connect();
            Equal("opened by hand, it waits", "", rig.Running);
        }
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Preferences.AlwaysStartIdling = false;
            rig.Idler.CarryOnWhenLoaded = true;
            rig.Connect();
            Equal("stays paused when set to", "", rig.Running);
        }
        using (var rig = new Rig(folder, (1, 1, 5), (2, 1, 5)))
        {
            rig.Idler.CarryOnWhenLoaded = true;
            rig.Site.Account = null;
            rig.Connect();
            Equal("asks to sign in", "Sign in to Steam", string.Join(";", rig.Notices));
            rig.Site.Account = 7;
            rig.Connect();
            Equal("starts although it was paused, with the same game", "2", rig.Running);
        }
    }

    private static void SurvivesWebsiteTrouble(string folder)
    {
        using var rig = new Rig(folder, (1, 2, 5));
        rig.Connect();
        rig.StartOrPause();
        rig.Site.Problem = new InvalidOperationException("Website down.");
        rig.Idle(10); // right at the check
        Equal("keeps idling", "1 10 min The last check failed: Website down.", $"{rig.Running} {rig.Idler.TimeUntil(rig.Idler.NextCheck)} {rig.Idler.Status}");
        rig.Idle(40);
        Equal("one notice an hour", "Could not check card drops", string.Join(";", rig.Notices));
        rig.Site.Problem = new SignedOutException();
        rig.Idle(30);
        Equal("signed out", "True Sign in to Steam again", rig.Idler.SessionExpired + " " + rig.Notices.Last());
        rig.Site.Problem = null;
        rig.Idle(11);
        Equal("recovers, message gone", "False ", rig.Idler.SessionExpired + " " + rig.Idler.Status);
    }

    private static void NoticesDropsBetweenRuns(string folder)
    {
        using (var rig = new Rig(folder, (1, 2, 5), (2, 3, 5), (3, 1, 5))) rig.Connect();
        using (var rig = new Rig(folder, (1, 1, 5), (2, 0, 5))) // game 3 was refunded
        {
            rig.Connect();
            Equal("drops while closed", "1x1;2x3", string.Join(";", rig.History.Records.Select(r => $"{r.AppId}x{r.Cards}")));
            Equal("they aren't timed", false, rig.History.Records.Any(r => r.Timed));
        }
    }

    private static void ForgetsTheAccountOnSignOut(string folder)
    {
        using var rig = new Rig(folder, (1, 2, 5));
        rig.Connect();
        rig.StartOrPause();
        rig.Site.Problem = new InvalidOperationException("still in use");
        rig.Run(rig.Idler.SignOutAsync);
        Equal("a failed sign-out isn't called signed out", " True still in use Paused", $"{rig.Running} {rig.Idler.Account != null} {rig.Idler.Status} {rig.Idler.Queue.State}");
        rig.Site.Problem = null;
        rig.Run(rig.Idler.SignOutAsync);
        Equal("signed out", " 0 True 0", $"{rig.Running} {rig.Idler.Queue.Games.Count} {rig.Idler.Account == null} {rig.History.KnownGames.Count}");
        Equal("the last game is forgotten", 0u, Preferences.Load(Path.Combine(folder, "settings.json")).LastGame);
        rig.Connect();
        Equal("asks to sign in", "Sign in to Steam to see your card drops.", rig.Idler.Status);
    }

    private static void RunsOneActionAtATime(string folder)
    {
        using var rig = new Rig(folder);
        var first = new TaskCompletionSource();
        int second = 0;
        Task running = rig.Idler.RunAsync(() => first.Task);
        rig.Run(() => { second++; return Task.CompletedTask; });
        Equal("a second action is dropped", "True 0", rig.Idler.IsBusy + " " + second);
        first.SetException(new InvalidOperationException("Broken."));
        running.GetAwaiter().GetResult();
        Equal("a failure is shown", "False Broken. Broken.", $"{rig.Idler.IsBusy} {rig.Idler.Status} {string.Join(";", rig.Failures)}");
    }
}
