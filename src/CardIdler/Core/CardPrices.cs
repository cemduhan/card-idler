using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace CardIdler.Core;

/// <summary>
/// What cards are worth: each game's average card price, downloaded at most once a day and kept in
/// prices.json. One download covers every game, so it says nothing about which games the user has.
/// Exchange rates are kept with them, and are only downloaded when the values aren't shown in dollars.
/// </summary>
public sealed class CardPrices
{
    private sealed class Saved
    {
        public DateTimeOffset Updated { get; set; }
        public DateTimeOffset LastTry { get; set; }

        /// <summary>What a buyer pays for an average card, in US cents, by app id.</summary>
        public Dictionary<uint, double> Cents { get; set; } = [];

        public DateTimeOffset RatesUpdated { get; set; }
        public DateTimeOffset RatesLastTry { get; set; }

        /// <summary>What a US dollar is worth, by currency code.</summary>
        public Dictionary<string, double> Rates { get; set; } = [];

        /// <summary>The currency Steam shows the user, or null when not known.</summary>
        public string SteamCurrency { get; set; }
        public DateTimeOffset CurrencyUpdated { get; set; }
        public DateTimeOffset CurrencyLastTry { get; set; }
    }

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(1), RetryInterval = TimeSpan.FromHours(1);

    private readonly string path;
    private readonly Func<Task<string>> downloadPrices, downloadRates;
    private readonly TimeProvider time;
    private readonly Saved saved = new();
    private bool updating;

    public CardPrices(string folder, Func<Task<string>> downloadPrices, Func<Task<string>> downloadRates, TimeProvider time = null)
    {
        path = Path.Combine(folder, "prices.json");
        this.downloadPrices = downloadPrices;
        this.downloadRates = downloadRates;
        this.time = time ?? TimeProvider.System;
        try
        {
            if (File.Exists(path)) saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) ?? saved;
            saved.Cents ??= [];
            saved.Rates ??= [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Only a copy of what the website has; it is downloaded again.
        }
    }

    /// <summary>When the prices were downloaded, or null when there are none.</summary>
    public DateTimeOffset? Updated => saved.Cents.Count > 0 ? saved.Updated : null;

    /// <summary>The currency code the user picked, or empty to use Steam's.</summary>
    public string Choice { get; set; } = "";

    private string WantedCurrency => Choice != "" ? Choice : saved.SteamCurrency ?? Currency.Dollars;

    /// <summary>Dollars until the wanted currency has a rate.</summary>
    public string ShownCurrency => saved.Rates.ContainsKey(WantedCurrency) ? WantedCurrency : Currency.Dollars;
    public bool IsRateMissing => ShownCurrency != WantedCurrency;

    /// <summary>When the exchange rates were downloaded.</summary>
    public DateTimeOffset RatesUpdated => saved.RatesUpdated;

    /// <summary>Whether to look up Steam's currency, which goes before downloading.</summary>
    public bool IsCurrencyDue => Choice == "" && IsOld(saved.CurrencyUpdated, saved.CurrencyLastTry);

    private bool ArePricesDue => IsOld(saved.Updated, saved.LastTry);
    private bool AreRatesDue => WantedCurrency != Currency.Dollars && IsOld(saved.RatesUpdated, saved.RatesLastTry);
    public bool IsDue => !updating && (ArePricesDue || AreRatesDue);

    private bool IsOld(DateTimeOffset updated, DateTimeOffset lastTry) => HasPassed(updated, UpdateInterval) && HasPassed(lastTry, RetryInterval);

    /// <summary>Also true for a moment in the future, which means the PC's clock was wrong.</summary>
    private bool HasPassed(DateTimeOffset since, TimeSpan interval)
    {
        TimeSpan age = time.GetUtcNow() - since;
        return age >= interval || age < TimeSpan.Zero;
    }

    /// <summary>Asks for the currency code Steam uses, or null. Without an answer the last one stays.</summary>
    public async Task FindCurrencyAsync(Func<Task<string>> read)
    {
        saved.CurrencyLastTry = time.GetUtcNow();
        try
        {
            string found = await read();
            if (found == null) return;
            saved.SteamCurrency = found;
            saved.CurrencyUpdated = saved.CurrencyLastTry;
        }
        catch (InvalidOperationException)
        {
            // The website is having trouble. Not worth a message; it is tried again in an hour.
        }
        finally
        {
            Save();
        }
    }

    /// <summary>For when another account may be next.</summary>
    public void ForgetCurrency()
    {
        saved.SteamCurrency = null;
        saved.CurrencyUpdated = saved.CurrencyLastTry = default;
        Save();
    }

    /// <summary>Downloads what is due. False when something failed; the old prices or rates stay.</summary>
    public async Task<bool> UpdateAsync()
    {
        if (updating) return false;
        updating = true;
        try
        {
            bool worked = true;
            if (ArePricesDue)
            {
                saved.LastTry = time.GetUtcNow();
                Dictionary<uint, double> cents = await ReadAsync(downloadPrices, ParsePrices);
                if (cents.Count > 0) (saved.Cents, saved.Updated) = (cents, saved.LastTry);
                else worked = false;
            }
            if (AreRatesDue)
            {
                saved.RatesLastTry = time.GetUtcNow();
                Dictionary<string, double> rates = await ReadAsync(downloadRates, ParseRates);
                if (rates.Count > 0) (saved.Rates, saved.RatesUpdated) = (rates, saved.RatesLastTry);
                else worked = false;
            }
            return worked;
        }
        finally
        {
            Save();
            updating = false;
        }
    }

    /// <summary>Empty when the website can't be reached or its answer can't be read.</summary>
    private static async Task<Dictionary<TKey, double>> ReadAsync<TKey>(Func<Task<string>> download, Func<string, Dictionary<TKey, double>> parse)
    {
        try
        {
            return parse(await download());
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return [];
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(saved));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The prices still work until the app closes.
        }
    }

    /// <summary>
    /// Reads entries like [["620","Portal 2"], 8, "$0.59", 1798638230, 1]: the game, cards in its set, the price of
    /// the set, when that was, and 0 when some of its cards aren't on the market. Those are left out.
    /// </summary>
    private static Dictionary<uint, double> ParsePrices(string json)
    {
        var cents = new Dictionary<uint, double>();
        using JsonDocument page = JsonDocument.Parse(json);
        if (page.RootElement.ValueKind != JsonValueKind.Object || !page.RootElement.TryGetProperty("data", out JsonElement data) ||
            data.ValueKind != JsonValueKind.Array) return cents;
        foreach (JsonElement entry in data.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() < 5) continue;
            JsonElement game = entry[0];
            if (game.ValueKind != JsonValueKind.Array || game.GetArrayLength() == 0 || !uint.TryParse(game[0].ToString(), out uint appId)) continue;
            if (!int.TryParse(entry[1].ToString(), out int cards) || cards <= 0 || entry[4].ToString() != "1") continue;
            string price = entry[2].ToString();
            if (price.StartsWith('$') && decimal.TryParse(price[1..], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal dollars) && dollars > 0)
                cents[appId] = (double)(dollars * 100 / cards);
        }
        return cents;
    }

    /// <summary>Reads {"rates":{"USD":1,"EUR":0.94}}, the value of one US dollar.</summary>
    private static Dictionary<string, double> ParseRates(string json)
    {
        var rates = new Dictionary<string, double>();
        using JsonDocument page = JsonDocument.Parse(json);
        if (page.RootElement.ValueKind != JsonValueKind.Object || !page.RootElement.TryGetProperty("rates", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Object) return rates;
        foreach (Currency currency in Currency.All)
            if (list.TryGetProperty(currency.Code, out JsonElement rate) && rate.ValueKind == JsonValueKind.Number && rate.GetDouble() > 0)
                rates[currency.Code] = rate.GetDouble();
        return rates;
    }

    /// <summary>What a buyer pays for one of a game's cards, in US cents, or 0 without a price.</summary>
    public double PriceOf(uint appId) => saved.Cents.GetValueOrDefault(appId);

    /// <summary>What the user would get for a game's cards, in US cents, or null without a price.</summary>
    public int? ValueOf(uint appId, int cards) =>
        saved.Cents.TryGetValue(appId, out double price) ? AfterFees((int)Math.Round(price)) * cards : null;

    /// <summary>
    /// What a seller gets for what a buyer pays. Steam adds 5% and the game's publisher 10% to the
    /// seller's price, each at least a cent and rounded down.
    /// </summary>
    public static int AfterFees(int buyerPays)
    {
        int seller = Math.Max(0, buyerPays);
        while (seller > 0 && seller + Math.Max(1, seller / 20) + Math.Max(1, seller / 10) > buyerPays) seller--;
        return seller;
    }

    /// <summary>US cents as text in the shown currency.</summary>
    public string Format(long cents) =>
        Currency.Find(ShownCurrency).Format(cents / 100.0 * (ShownCurrency == Currency.Dollars ? 1 : saved.Rates[ShownCurrency]));
}