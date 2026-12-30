using System.Net;

namespace CardIdler;

/// <summary>
/// The websites besides Steam's that the app gets something from. Everybody gets the same answer, so
/// they aren't told anything about the user.
/// </summary>
public static class Websites
{
    // Steam Card Exchange, a fan site that lists the card prices of every game in one file.
    private const string Prices = "https://www.steamcardexchange.net/api/request.php?GetBadgePrices_Guest";

    // Free without a key when credited, which the README and Settings do. Covers all of Steam's currencies.
    private const string Rates = "https://open.er-api.com/v6/latest/USD";

    private const string LatestRelease = "https://api.github.com/repos/cemduhan/card-idler/releases/latest";

    /// <summary>For people; the address above is for the app.</summary>
    public const string DownloadPage = "https://github.com/cemduhan/card-idler/releases/latest";

    public static Task<string> DownloadPricesAsync() => DownloadAsync(Prices);
    public static Task<string> DownloadRatesAsync() => DownloadAsync(Rates);
    public static Task<string> DownloadLatestReleaseAsync() => DownloadAsync(LatestRelease);

    private static async Task<string> DownloadAsync(string url)
    {
        // Used once a day, so there is no connection worth keeping.
        using var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 20_000_000 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CardIdler"); // GitHub refuses requests without a name
        return await client.GetStringAsync(url);
    }
}