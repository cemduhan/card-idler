using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace CardIdler.Core
{
    public sealed class CardGame
    {
        public uint AppId { get; set; }
        public string Name { get; set; }
        public int DropsRemaining { get; set; }
        public double HoursPlayed { get; set; }

        /// <summary>Hours idled alone since the last drop, or since the app started.</summary>
        public double HoursWithoutDrop { get; set; }
    }

    /// <summary>Reads Steam community pages. Pages must be requested with l=english.</summary>
    public static class BadgeParser
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

        private static readonly Regex RowStart = new Regex(@"<div[^>]*class=""badge_row[\s""]", Options);
        private static readonly Regex GameLink = new Regex(@"/gamecards/(\d+)", Options);
        private static readonly Regex Title = new Regex(@"<div[^>]*class=""badge_title""[^>]*>(.*?)<", Options);
        private static readonly Regex Drops = new Regex(@"class=""progress_info_bold""[^>]*>\s*(No|[\d,]+)\s+card drops? remaining", Options);
        private static readonly Regex Hours = new Regex(@"([\d,]+(?:\.\d+)?)\s+hrs? on record", Options);
        private static readonly Regex PageLink = new Regex(@"[?&](?:amp;)?p=(\d+)", Options);
        private static readonly Regex SignedOut = new Regex(@"g_steamID\s*=\s*false", Options);
        private static readonly Regex SteamId = new Regex(@"g_steamID\s*=\s*""(\d{17})""", Options);

        /// <summary>The signed-in account's SteamID64, or null when signed out.</summary>
        public static ulong? GetSignedInSteamId(string html)
        {
            Match match = SteamId.Match(html ?? "");
            return match.Success ? ulong.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : (ulong?)null;
        }

        /// <summary>True only when Steam clearly says nobody is signed in, not for error pages.</summary>
        public static bool IsSignedOut(string html)
        {
            return SignedOut.IsMatch(html ?? "");
        }

        /// <summary>Games on a badges page that still have card drops.</summary>
        public static List<CardGame> ParseGames(string html)
        {
            html = html ?? "";
            var games = new List<CardGame>();
            int[] starts = RowStart.Matches(html).Cast<Match>().Select(m => m.Index).ToArray();

            for (int i = 0; i < starts.Length; i++)
            {
                int end = i + 1 < starts.Length ? starts[i + 1] : html.Length;
                string row = html.Substring(starts[i], end - starts[i]);

                Match link = GameLink.Match(row);
                int? drops = ParseDropsRemaining(row);
                uint appId;
                if (!link.Success || drops == null || drops == 0 ||
                    !uint.TryParse(link.Groups[1].Value, out appId) || games.Any(g => g.AppId == appId))
                    continue;

                Match title = Title.Match(row);
                string name = title.Success
                    ? WebUtility.HtmlDecode(title.Groups[1].Value).Replace('\u00a0', ' ').Trim()
                    : "";
                Match hours = Hours.Match(row);

                games.Add(new CardGame
                {
                    AppId = appId,
                    Name = name.Length > 0 ? name : "App " + appId,
                    DropsRemaining = drops.Value,
                    HoursPlayed = hours.Success
                        ? double.Parse(hours.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture)
                        : 0
                });
            }
            return games;
        }

        /// <summary>
        /// Drops left, or null when the page doesn't say. Null must never be treated as
        /// zero: an error or signed-out page would otherwise look like a finished game.
        /// </summary>
        public static int? ParseDropsRemaining(string html)
        {
            Match match = Drops.Match(html ?? "");
            if (!match.Success) return null;
            string value = match.Groups[1].Value;
            return value.Equals("No", StringComparison.OrdinalIgnoreCase)
                ? 0
                : int.Parse(value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
        }

        public static int ParsePageCount(string html)
        {
            // Only look at pagination links, not at every link that happens to have a p= parameter.
            int max = 1;
            foreach (Match link in Regex.Matches(html ?? "", @"<a[^>]*class=""pagelink""[^>]*>", Options))
            {
                Match page = PageLink.Match(link.Value);
                int number;
                if (page.Success && int.TryParse(page.Groups[1].Value, out number)) max = Math.Max(max, number);
            }
            return max;
        }
    }
}
