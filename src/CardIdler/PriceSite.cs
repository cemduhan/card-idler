using System.Net;

namespace CardIdler;

/// <summary>
/// The websites card values come from. Both answer with one list for everybody, so they aren't told
/// anything about the user.
/// </summary>
public static class PriceSite
{
    // Steam Card Exchange, a fan site that lists the card prices of every game in one file.
    private const string Prices = "https://www.steamcardexchange.net/api/request.php?GetBadgePrices_Guest";

    // Free without a key when credited, which the README and Settings do. Covers all of Steam's currencies.
    private const string Rates = "https://open.er-api.com/v6/latest/USD";

    public static Task<string> DownloadPricesAsync() => DownloadAsync(Prices);
    public static Task<string> DownloadRatesAsync() => DownloadAsync(Rates);

    private static async Task<string> DownloadAsync(string url)
    {
        // Used once a day, so there is no connection worth keeping.
        using var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 20_000_000 };
        return await client.GetStringAsync(url);
    }
}