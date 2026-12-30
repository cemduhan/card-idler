using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CardIdler.Core;

internal static class CardPricesTests
{
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Follows the site's format: [[app id, name], cards in the set, price of the set, time, complete].
    private const string Page = @"{""data"":[
        [[""10"",""Ten""],5,""$0.50"",1798641111,1],
        [[""20"",""Twenty""],8,""$1,000.00"",1798641111,1],
        [[""30"",""Cards missing""],5,""$0.50"",1798641111,0],
        [[""40"",""No price""],5,""$0.00"",1798641111,1],
        [[""50"",""No cards""],0,""$0.50"",1798641111,1],
        [[""60"",""Not dollars""],5,""0,50€"",1798641111,1],
        ""nonsense"", [], [[""x"",""Bad id""],5,""$0.50"",1,1] ]}";

    private static void Equal<T>(string name, T expected, T actual) => Tests.Equal("prices: " + name, expected, actual);

    public static void Run()
    {
        Fees();
        string folder = Path.Combine(Path.GetTempPath(), "CardIdlerTests-" + Guid.NewGuid());
        try { DownloadsOnceADay(folder); }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        try { UsesTheRightCurrency(folder); }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        FindsTheCurrency();
    }

    private static void Fees()
    {
        // What the seller gets for what the buyer pays, in cents.
        foreach ((int buyer, int seller) in new[] { (0, 0), (2, 0), (3, 1), (7, 5), (10, 8), (25, 22), (100, 88), (1150, 1000) })
            Equal($"after fees from {buyer}", seller, CardPrices.AfterFees(buyer));
    }

    private static void FindsTheCurrency()
    {
        // As on Steam's market page: JSON inside a script's text, with other prices' currencies around it.
        const string page = @"x\""eCurrency\"":1,\""a\"":1},{\""filterConfig\"":{\""currency\"":{\""strSymbol\"":\""€\"",\""bSuffixSymbol\"":false,\""eCurrency\"":3,\""strDecimalSymbol\"":\"",\""},\""maxPrice\"":1},\""eCurrency\"":8";
        Equal("market page", "EUR", Currency.FindOnMarketPage(page));
        Equal("older market page", "GBP", Currency.FindOnMarketPage(@"var g_rgWalletInfo = {""wallet_currency"":2,""wallet_country"":""GB""};"));
        Equal("unknown currency", (string)null, Currency.FindOnMarketPage(page.Replace(":3,", ":999,")));
        Equal("no currency", (string)null, Currency.FindOnMarketPage("<html></html>"));
        Equal("every code once", Currency.All.Count, Currency.All.Select(c => c.Code).Distinct().Count());
        Equal("every number once", Currency.All.Count, Currency.All.Select(c => c.SteamId).Distinct().Count());
        Equal("a wrong choice is ignored", "", LoadChoice("XXX"));
        Equal("a choice is kept", "PLN", LoadChoice("PLN"));
    }

    private static string LoadChoice(string code)
    {
        string path = Path.GetTempFileName();
        try
        {
            new Preferences { Currency = code }.Save(path);
            return Preferences.Load(path).Currency;
        }
        finally { File.Delete(path); }
    }

    private static void UsesTheRightCurrency(string folder)
    {
        var time = new FakeTime();
        int downloads = 0, rateDownloads = 0;
        string rates = @"{""result"":""success"",""rates"":{""USD"":1,""EUR"":0.5,""JPY"":150.4,""PLN"":4,""GBP"":0,""CHF"":""x""}}";
        CardPrices Open() => new(folder, () => { downloads++; return Task.FromResult(Page); }, () => { rateDownloads++; return Task.FromResult(rates); }, time);
        void Update(CardPrices p) => p.UpdateAsync().GetAwaiter().GetResult();
        void Find(CardPrices p, Func<Task<string>> read) => p.FindCurrencyAsync(read).GetAwaiter().GetResult();

        CardPrices prices = Open();
        Equal("automatic asks Steam", true, prices.IsCurrencyDue);
        Find(prices, () => throw new InvalidOperationException("Website trouble."));
        Equal("trouble: not again right away", "False USD", prices.IsCurrencyDue + " " + prices.ShownCurrency);
        Update(prices);
        Equal("dollars need no rates", "1 0 False", $"{downloads} {rateDownloads} {prices.IsDue}");
        Equal("dollars", "$0.05 $12.30 $1234.00", $"{prices.Format(5)} {prices.Format(1230)} {prices.Format(123400)}");
        time.Now = time.Now.AddHours(1);
        Equal("again in an hour", true, prices.IsCurrencyDue);
        Find(prices, () => Task.FromResult("EUR"));
        Equal("found", "False USD True", $"{prices.IsCurrencyDue} {prices.ShownCurrency} {prices.IsDue}");
        Update(prices);
        Equal("only the rates were missing", "1 1 False", $"{downloads} {rateDownloads} {prices.IsDue}");
        Equal("euros", "EUR €6.15", prices.ShownCurrency + " " + prices.Format(1230));
        prices = Open();
        Equal("remembered after a restart", "False False EUR", $"{prices.IsCurrencyDue} {prices.IsDue} {prices.ShownCurrency}");

        prices.Choice = "JPY";
        Equal("whole yen", "¥150", prices.Format(100));
        prices.Choice = "PLN";
        Equal("symbol at the end", "0.40 zł", prices.Format(10));
        foreach (string missing in new[] { "GBP", "CHF", "NOK" })
        {
            prices.Choice = missing;
            Equal("dollars without a rate for " + missing, "USD $0.10", prices.ShownCurrency + " " + prices.Format(10));
        }
        prices.Choice = "USD";
        Equal("chosen dollars", "False $0.10", prices.IsCurrencyDue + " " + prices.Format(10));

        prices.Choice = "";
        time.Now = time.Now.AddDays(1);
        Equal("all due after a day", "True True", $"{prices.IsCurrencyDue} {prices.IsDue}");
        rates = "<html>";
        Update(prices);
        Equal("old rates stay", "2 2 €0.05", $"{downloads} {rateDownloads} {prices.Format(10)}");
        prices.ForgetCurrency();
        Equal("forgotten with the account", "True USD", prices.IsCurrencyDue + " " + Open().ShownCurrency);
    }

    private static void DownloadsOnceADay(string folder)
    {
        var time = new FakeTime();
        int downloads = 0;
        Func<Task<string>> answer = () => Task.FromResult(Page);
        CardPrices Open() => new(folder, () => { downloads++; return answer(); }, () => throw new InvalidOperationException("not needed for dollars"), time);
        bool Update(CardPrices p) => p.UpdateAsync().GetAwaiter().GetResult();

        CardPrices prices = Open();
        Equal("due at first", true, prices.IsDue);
        Equal("unknown at first", (int?)null, prices.ValueOf(10, 1));
        Equal("updated", true, Update(prices));
        Equal("one card", (int?)8, prices.ValueOf(10, 1));
        Equal("three cards", (int?)24, prices.ValueOf(10, 3));
        Equal("thousands", true, prices.ValueOf(20, 1) > 10000);
        foreach (uint id in new uint[] { 30, 40, 50, 60, 70 }) Equal("no price for " + id, (int?)null, prices.ValueOf(id, 1));

        time.Now = time.Now.AddHours(23);
        Equal("not due the same day", false, prices.IsDue);
        prices = Open();
        Equal("nor after a restart", false, prices.IsDue);
        Equal("prices survive a restart", (int?)8, prices.ValueOf(10, 1));
        time.Now = time.Now.AddHours(1);
        Equal("due after a day", true, prices.IsDue);

        foreach (Func<Task<string>> bad in new Func<Task<string>>[]
        {
            () => throw new HttpRequestException("down"), () => throw new TaskCanceledException("slow"),
            () => Task.FromResult("<html>"), () => Task.FromResult("{}"), () => Task.FromResult("{\"data\":[]}"), () => Task.FromResult("[1]"),
        })
        {
            answer = bad;
            Equal("failed", false, Update(prices));
            Equal("old prices stay", (int?)8, prices.ValueOf(10, 1));
            Equal("not again right away", false, prices.IsDue);
            Equal("nor after a restart", false, Open().IsDue);
            time.Now = time.Now.AddHours(1);
            Equal("again in an hour", true, prices.IsDue);
        }

        var slow = new TaskCompletionSource<string>();
        answer = () => slow.Task;
        downloads = 0;
        Task<bool> first = prices.UpdateAsync();
        Equal("not due while downloading", false, prices.IsDue);
        Equal("only one download at a time", false, Update(prices));
        slow.SetResult(Page);
        Equal("the first one finishes", "True 1", first.GetAwaiter().GetResult() + " " + downloads);

        time.Now = time.Now.AddDays(-30);
        Equal("a clock set back doesn't block it for long", true, Open().IsDue);
        File.WriteAllText(Path.Combine(folder, "prices.json"), "{ broken");
        Equal("a broken file is ignored", true, Open().IsDue);
    }
}