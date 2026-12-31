using CardIdler;
using CardIdler.Core;
using CardIdler.Steam;

// Stand-ins for Steam, its website and the idle processes. All games are made up.

internal sealed class FakeSteam : ISteam
{
    public int? ProcessId { get; set; } = 100;
    public ulong? ActiveSteamId { get; set; } = 7;
    public List<(uint AppId, string Name)> Running = [];
    public List<(uint AppId, string Name)> GetRunningGames() => [.. Running];
}

internal sealed class FakeRunner : IIdleRunner
{
    public List<uint> Games = [];
    public bool AllAlive => true;
    public bool IsOurs(uint appId) => Games.Contains(appId);
    public void StopAll() => Games.Clear();
    public void Dispose() => StopAll();
    public Task<List<uint>> SetGamesAsync(IReadOnlyCollection<uint> appIds, IProgress<int> progress)
    {
        Games = [.. appIds];
        return Task.FromResult(new List<uint>());
    }
}

internal sealed class FakeBrowser : IBrowser
{
    public static readonly (string Name, int Drops, double Hours)[] MadeUp =
    [
        ("Lantern Harbor", 3, 2.6), ("Clockwork Orchard", 2, 4.1), ("Paper Knights", 4, 2.2), ("Starlight Courier", 1, 11.8),
        ("Moss & Marble", 3, 3.4), ("Tiny Tram Tycoon", 5, 3.0), ("Winter Signal", 2, 6.7), ("The Last Lighthouse", 3, 2.0),
        ("Gearbound", 4, 2.9), ("Echoes of Saltmere", 3, 5.3), ("Pocket Observatory", 1, 18.2), ("Rooftop Gardener", 2, 1.4),
    ];

    public ulong? Account = 7;
    public string CurrentPage = "";
    public Dictionary<uint, int> Drops = MadeUp.Select((g, i) => ((uint)(i + 1), g.Drops)).ToDictionary(g => g.Item1, g => g.Drops);
    public bool SignInShown;

    public event Action PageLoaded;
    public bool IsReady { get; private set; }
    public string Host => "steamcommunity.com";
    public Task InitializeAsync() { IsReady = true; return Task.CompletedTask; }
    public void ShowSignIn() => SignInShown = true;
    public Task SignOutAsync() { Account = null; return Task.CompletedTask; }
    public Task<string> ReadCurrentPageAsync() => Task.FromResult(CurrentPage);
    public Task<string> GetCurrencyAsync() => Task.FromResult("EUR");
    public Task<ulong?> GetSignedInSteamIdAsync() => Task.FromResult(Account);
    public Task<int?> GetDropsRemainingAsync(uint appId) => Task.FromResult<int?>(Drops[appId]);
    public Task<List<CardGame>> GetGamesAsync(IProgress<string> progress) => Task.FromResult(MadeUp
        .Select((g, i) => new CardGame { AppId = (uint)(i + 1), Name = g.Name, DropsRemaining = Drops[(uint)(i + 1)], HoursPlayed = g.Hours })
        .Where(g => g.DropsRemaining > 0).ToList());

    /// <summary>Steam shows a page after the user has done something on it.</summary>
    public void Load(string page)
    {
        CurrentPage = page;
        PageLoaded?.Invoke();
    }
}

/// <summary>The app's parts around the stand-ins, with its files in one folder.</summary>
internal sealed class Rig : IDisposable
{
    public readonly FakeSteam Steam = new();
    public readonly FakeRunner Runner = new();
    public readonly FakeBrowser Browser = new();
    public readonly Preferences Preferences;
    public readonly MainModel Model;
    public bool StartsWithWindows;

    public Rig(string folder, string steamFolder = null, Func<Task<string>> release = null)
    {
        string settings = Path.Combine(folder, "settings.json");
        Preferences = Preferences.Load(settings);
        Model = new MainModel(Preferences, settings, new DropHistory(folder), Browser, Runner, Steam,
            new CardPrices(folder, () => Task.FromResult(Prices), () => Task.FromResult("{\"rates\":{\"USD\":1,\"EUR\":0.5}}")),
            new UpdateCheck("1.0.0", Preferences, release ?? (() => Task.FromResult("{}"))), new GamePictures(steamFolder))
        {
            StartsWithWindows = () => StartsWithWindows, SetStartWithWindows = on => StartsWithWindows = on, SettingsDelay = TimeSpan.Zero,
        };
    }

    // Card sets of five; a card of game 11 is the most valuable. The last game has no price.
    private static string Prices => "{\"data\":[" + string.Join(",", FakeBrowser.MadeUp.Take(11).Select((_, i) =>
        $"[[\"{i + 1}\",\"x\"],5,\"${0.5 + i * 0.25:0.00}\",1,1]".Replace(',' + "00\"", ".00\""))) + "]}";

    public void Dispose() => Model.Dispose();
}
