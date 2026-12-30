using System.Text.Json;
using CardIdler.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CardIdler.Steam;

/// <summary>
/// Reads Steam community pages through an embedded Edge browser. The session stays in the
/// browser's own profile, which encrypts cookies for this Windows user. This program never
/// reads the password or the cookies.
/// </summary>
public sealed class CommunityBrowser(WebView2 view) : ICardSite
{
    private const string Community = "https://steamcommunity.com";
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task InitializeAsync()
    {
        string profile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardIdler", "Browser");
        var environment = await CoreWebView2Environment.CreateAsync(null, profile);
        await view.EnsureCoreWebView2Async(environment);

        CoreWebView2Settings settings = view.CoreWebView2.Settings;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.AreDevToolsEnabled = false;

        // This is a sign-in window, not a general browser: stay on Steam.
        view.CoreWebView2.NavigationStarting += (_, e) => e.Cancel = !IsSteamUrl(e.Uri);
        view.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
    }

    public static bool IsSteamUrl(string url) =>
        url == "about:blank" ||
        (Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps &&
         new[] { "steamcommunity.com", "steampowered.com" }.Any(
             host => uri.Host == host || uri.Host.EndsWith("." + host, StringComparison.Ordinal)));

    public void ShowSignIn() => view.CoreWebView2.Navigate(Community + "/login/home/?goto=my%2Fbadges%2F&l=english");

    public void SignOut() => view.CoreWebView2.CookieManager.DeleteAllCookies();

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

    /// <summary>The code of the currency Steam shows this account, or null when the page doesn't say.</summary>
    public async Task<string> GetCurrencyAsync()
    {
        string html = await LoadAsync("/market/?l=english");
        // The page's own script takes its data out of the HTML while loading and keeps it here.
        string data = JsonSerializer.Deserialize<string>(await view.CoreWebView2.ExecuteScriptAsync("JSON.stringify((window.SSR || {}).loaderData || null)"));
        return Currency.FindOnMarketPage(html + data);
    }

    /// <summary>The page the user is looking at, without loading anything. Empty for pages where the user signs in.</summary>
    public async Task<string> ReadCurrentPageAsync() => !SteamPages.MayRead(view.Source) ? "" :
        JsonSerializer.Deserialize<string>(
            await view.CoreWebView2.ExecuteScriptAsync("document.documentElement.outerHTML")) ?? "";

    private async Task<string> LoadSignedInAsync(string path)
    {
        string html = await LoadAsync(path);
        if (BadgeParser.GetSignedInSteamId(html) != null) return html;
        if (BadgeParser.IsSignedOut(html) || view.Source.AbsolutePath.StartsWith("/login", StringComparison.Ordinal))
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

            view.CoreWebView2.NavigationCompleted += Completed;
            try
            {
                view.CoreWebView2.Navigate(Community + path);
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
                view.CoreWebView2.NavigationCompleted -= Completed;
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
