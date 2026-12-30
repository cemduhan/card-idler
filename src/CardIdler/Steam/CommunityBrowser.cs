using System.Text.Json;
using CardIdler.Core;
using Microsoft.Web.WebView2.Core;

namespace CardIdler.Steam;

/// <summary>Steam's website in a browser that can also show the page where the user signs in.</summary>
public interface IBrowser : ICardSite
{
    event Action PageLoaded;

    /// <summary>False until InitializeAsync has worked.</summary>
    bool IsReady { get; }

    /// <summary>The website now open, such as "steamcommunity.com".</summary>
    string Host { get; }

    Task InitializeAsync();
    void ShowSignIn();

    /// <summary>The page the user is looking at, without loading anything. Empty for pages where the user signs in.</summary>
    Task<string> ReadCurrentPageAsync();

    /// <summary>The code of the currency Steam shows this account, or null when the page doesn't say.</summary>
    Task<string> GetCurrencyAsync();
}

/// <summary>
/// Reads Steam community pages through an embedded Edge browser. The session stays in the
/// browser's own profile, which encrypts cookies for this Windows user. This program never
/// reads the password or the cookies.
/// </summary>
public sealed class CommunityBrowser(string profile) : IBrowser, IDisposable
{
    private const string Community = "https://steamcommunity.com";
    private readonly SemaphoreSlim gate = new(1, 1);
    private CoreWebView2 core;

    /// <summary>The window the browser is part of. It doesn't have to be visible.</summary>
    public IntPtr Window { get; set; }

    /// <summary>Places and shows the browser; null until it is ready.</summary>
    public CoreWebView2Controller Controller { get; private set; }

    public event Action PageLoaded;
    public event Action Ready;
    public bool IsReady => core != null;
    public string Host => Source.Host;
    private Uri Source => new(core.Source);

    public async Task InitializeAsync()
    {
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, profile);
        Controller = await environment.CreateCoreWebView2ControllerAsync(Window);
        Controller.IsVisible = false; // pages load all the same
        CoreWebView2 created = Controller.CoreWebView2;

        CoreWebView2Settings settings = created.Settings;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.AreDevToolsEnabled = false;

        // This is a sign-in window, not a general browser: stay on Steam.
        created.NavigationStarting += (_, e) => e.Cancel = !IsSteamUrl(e.Uri);
        created.NewWindowRequested += (_, e) => e.Handled = true;
        created.NavigationCompleted += (_, _) => PageLoaded?.Invoke();
        core = created;
        Ready?.Invoke();
    }

    public static bool IsSteamUrl(string url) =>
        url == "about:blank" ||
        (Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps &&
         new[] { "steamcommunity.com", "steampowered.com" }.Any(
             host => uri.Host == host || uri.Host.EndsWith("." + host, StringComparison.Ordinal)));

    public void ShowSignIn() => core.Navigate(Community + "/login/home/?goto=my%2Fbadges%2F&l=english");

    public void SignOut() => core.CookieManager.DeleteAllCookies();

    /// <summary>The account signed in to Steam's website, or null when signed out.</summary>
    public async Task<ulong?> GetSignedInSteamIdAsync()
    {
        try
        {
            return BadgeParser.GetSignedInSteamId(await LoadSignedInAsync("/my/badges/?l=english"));
        }
        catch (SignedOutException)
        {
            return null;
        }
    }

    public async Task<List<CardGame>> GetGamesAsync(IProgress<string> progress)
    {
        var games = new List<CardGame>();
        int pages = 1;
        for (int page = 1; page <= pages; page++)
        {
            progress.Report(page == 1 ? "Reading badges..." : $"Reading badges, page {page} of {pages}...");
            string html = await LoadSignedInAsync($"/my/badges/?l=english&p={page}");
            pages = Math.Max(pages, BadgeParser.ParsePageCount(html));
            games.AddRange(BadgeParser.ParseGames(html).Where(g => games.All(known => known.AppId != g.AppId)));
        }
        return games;
    }

    public async Task<int?> GetDropsRemainingAsync(uint appId) =>
        BadgeParser.ParseDropsRemaining(await LoadSignedInAsync($"/my/gamecards/{appId}/?l=english"));

    public async Task<string> GetCurrencyAsync()
    {
        string html = await LoadAsync("/market/?l=english");
        // The page's own script takes its data out of the HTML while loading and keeps it here.
        string data = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("JSON.stringify((window.SSR || {}).loaderData || null)"));
        return Currency.FindOnMarketPage(html + data);
    }

    public async Task<string> ReadCurrentPageAsync() => !SteamPages.MayRead(Source) ? "" :
        JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("document.documentElement.outerHTML")) ?? "";

    private async Task<string> LoadSignedInAsync(string path)
    {
        string html = await LoadAsync(path);
        if (BadgeParser.GetSignedInSteamId(html) != null) return html;
        if (BadgeParser.IsSignedOut(html) || Source.AbsolutePath.StartsWith("/login", StringComparison.Ordinal))
            throw new SignedOutException();
        throw new InvalidOperationException("Steam's website returned an error page.");
    }

    private async Task<string> LoadAsync(string path)
    {
        await gate.WaitAsync();
        try
        {
            var done = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            void Completed(object sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e);

            core.NavigationCompleted += Completed;
            try
            {
                core.Navigate(Community + path);
                CoreWebView2NavigationCompletedEventArgs result = await done.Task.WaitAsync(TimeSpan.FromSeconds(45));
                if (!result.IsSuccess)
                    throw new InvalidOperationException($"Could not load Steam's website ({result.WebErrorStatus}, HTTP {result.HttpStatusCode}).");
                return await ReadCurrentPageAsync();
            }
            catch (TimeoutException)
            {
                throw new InvalidOperationException("Steam's website took too long to respond.");
            }
            finally
            {
                core.NavigationCompleted -= Completed;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => Controller?.Close();
}
