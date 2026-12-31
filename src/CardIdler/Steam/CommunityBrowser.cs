using System.Runtime.InteropServices;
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
    private int uses;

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
        // Crash reports would go to Microsoft and can contain parts of pages.
        var options = new CoreWebView2EnvironmentOptions { IsCustomCrashReportingEnabled = true };
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, profile, options);
        Controller = await CreateControllerAsync(environment);
        Controller.IsVisible = false; // pages load all the same
        CoreWebView2 created = Controller.CoreWebView2;

        CoreWebView2Settings settings = created.Settings;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.AreDevToolsEnabled = false;
        // Pages have no way to talk to this program.
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;

        // This is a sign-in window, not a general browser: stay on Steam.
        created.NavigationStarting += (_, e) => e.Cancel = !IsSteamUrl(e.Uri);
        created.NewWindowRequested += (_, e) => e.Handled = true;
        created.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        created.DownloadStarting += (_, e) => e.Cancel = true;
        created.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny; // camera, location and so on
        created.NavigationCompleted += (_, _) => PageLoaded?.Invoke();
        core = created;
        Ready?.Invoke();
    }

    /// <summary>Right after another version closed, its browser may still hold the profile for a moment.</summary>
    private async Task<CoreWebView2Controller> CreateControllerAsync(CoreWebView2Environment environment)
    {
        for (int tries = 1; ; tries++)
        {
            try
            {
                return await environment.CreateCoreWebView2ControllerAsync(Window);
            }
            catch (Exception ex) when (tries < 10 && ex is COMException or InvalidOperationException)
            {
                await Task.Delay(1000);
            }
        }
    }

    public static bool IsSteamUrl(string url) =>
        url == "about:blank" ||
        (Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps &&
         new[] { "steamcommunity.com", "steampowered.com" }.Any(
             host => uri.Host == host || uri.Host.EndsWith("." + host, StringComparison.Ordinal)));

    public void ShowSignIn()
    {
        Wake();
        core.Navigate(Community + "/login/home/?goto=my%2Fbadges%2F&l=english");
    }

    public async Task SignOutAsync()
    {
        await NavigateAsync("about:blank"); // so the open page can't save anything again
        try
        {
            // Cookies, saved pages, history and the rest.
            await core.Profile.ClearBrowsingDataAsync();
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("The sign-in could not be deleted. Try again. " + ex.Message);
        }
    }

    /// <summary>Drops are checked every 10 minutes, so the browser sleeps and gives memory back in between.</summary>
    private async Task RestAsync()
    {
        int use = uses;
        await Task.Delay(TimeSpan.FromSeconds(5)); // another page often follows
        if (use != uses || Controller.IsVisible) return;
        core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        try
        {
            await core.TrySuspendAsync();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // It just stays awake.
        }
        if (use != uses) Wake();
    }

    private void Wake()
    {
        uses++;
        core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        if (core.IsSuspended) core.Resume();
    }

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
        await NavigateAsync(Community + "/market/?l=english");
        string html = await ReadCurrentPageAsync();
        // The page's own script takes its data out of the HTML while loading and keeps it here.
        string data = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("JSON.stringify((window.SSR || {}).loaderData || null)"));
        return Currency.FindOnMarketPage(html + data);
    }

    public async Task<string> ReadCurrentPageAsync() => !SteamPages.MayRead(Source) ? "" :
        JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("document.documentElement.outerHTML")) ?? "";

    private async Task<string> LoadSignedInAsync(string path)
    {
        await NavigateAsync(Community + path);
        string html = await ReadCurrentPageAsync();
        if (BadgeParser.GetSignedInSteamId(html) != null) return html;
        if (BadgeParser.IsSignedOut(html) || Source.AbsolutePath.StartsWith("/login", StringComparison.Ordinal))
            throw new SignedOutException();
        throw new InvalidOperationException("Steam's website returned an error page.");
    }

    private async Task NavigateAsync(string url)
    {
        await gate.WaitAsync();
        Wake();
        try
        {
            var done = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            void Completed(object sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e);

            core.NavigationCompleted += Completed;
            try
            {
                core.Navigate(url);
                CoreWebView2NavigationCompletedEventArgs result = await done.Task.WaitAsync(TimeSpan.FromSeconds(45));
                if (!result.IsSuccess)
                    throw new InvalidOperationException($"Could not load Steam's website ({result.WebErrorStatus}, HTTP {result.HttpStatusCode}).");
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
            _ = RestAsync();
        }
    }

    public void Dispose() => Controller?.Close();
}
