using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CardIdler.Core;

/// <summary>A currency Steam uses, with Steam's number for it. The symbol goes before or after the amount.</summary>
public sealed record Currency(int SteamId, string Code, string Name, string Before, string After = "", bool WholeOnly = false)
{
    public const string Dollars = "USD";

    public static readonly IReadOnlyList<Currency> All =
    [
        new(34, "ARS", "Argentine peso", "ARS$ "),
        new(21, "AUD", "Australian dollar", "A$ "),
        new(7, "BRL", "Brazilian real", "R$ "),
        new(2, "GBP", "British pound", "£"),
        new(20, "CAD", "Canadian dollar", "CDN$ "),
        new(25, "CLP", "Chilean peso", "CLP$ ", WholeOnly: true),
        new(23, "CNY", "Chinese yuan", "¥ "),
        new(27, "COP", "Colombian peso", "COL$ ", WholeOnly: true),
        new(40, "CRC", "Costa Rican colón", "₡", WholeOnly: true),
        new(32, "AED", "Emirati dirham", "", " AED"),
        new(3, "EUR", "Euro", "€"),
        new(29, "HKD", "Hong Kong dollar", "HK$ "),
        new(24, "INR", "Indian rupee", "₹ "),
        new(10, "IDR", "Indonesian rupiah", "Rp ", WholeOnly: true),
        new(35, "ILS", "Israeli shekel", "₪"),
        new(8, "JPY", "Japanese yen", "¥", WholeOnly: true),
        new(37, "KZT", "Kazakhstani tenge", "", " ₸", WholeOnly: true),
        new(38, "KWD", "Kuwaiti dinar", "", " KD"),
        new(11, "MYR", "Malaysian ringgit", "RM"),
        new(19, "MXN", "Mexican peso", "Mex$ "),
        new(22, "NZD", "New Zealand dollar", "NZ$ "),
        new(9, "NOK", "Norwegian krone", "", " kr"),
        new(26, "PEN", "Peruvian sol", "S/."),
        new(12, "PHP", "Philippine peso", "₱"),
        new(6, "PLN", "Polish złoty", "", " zł"),
        new(39, "QAR", "Qatari riyal", "", " QR"),
        new(5, "RUB", "Russian ruble", "", " ₽"),
        new(31, "SAR", "Saudi riyal", "", " SR"),
        new(13, "SGD", "Singapore dollar", "S$"),
        new(28, "ZAR", "South African rand", "R "),
        new(16, "KRW", "South Korean won", "₩ ", WholeOnly: true),
        new(4, "CHF", "Swiss franc", "CHF "),
        new(30, "TWD", "Taiwan dollar", "NT$ ", WholeOnly: true),
        new(14, "THB", "Thai baht", "฿"),
        new(17, "TRY", "Turkish lira", "", " TL"),
        new(18, "UAH", "Ukrainian hryvnia", "", "₴"),
        new(41, "UYU", "Uruguayan peso", "$U ", WholeOnly: true),
        new(1, Dollars, "US dollar", "$"),
        new(15, "VND", "Vietnamese dong", "", "₫", WholeOnly: true),
    ];

    public static Currency Find(string code) => All.FirstOrDefault(c => c.Code == code);

    public string Format(double amount) => Before + amount.ToString(WholeOnly ? "0" : "0.00", CultureInfo.InvariantCulture) + After;

    /// <summary>
    /// The code of the currency Steam's market shows this account, or null. Only looks at the currency's
    /// number, in the page's search filter or in the older wallet entry.
    /// </summary>
    public static string FindOnMarketPage(string html)
    {
        Match match = Regex.Match(html, @"wallet_currency\W{1,6}(\d+)");
        if (!match.Success) match = Regex.Match(html, @"filterConfig\W{1,8}currency\W+[^{}]*?eCurrency\W{1,6}(\d+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out int id) ? All.FirstOrDefault(c => c.SteamId == id)?.Code : null;
    }
}