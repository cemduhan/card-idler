using System;
using System.Globalization;
using System.Linq;

namespace CardIdler.Core
{
    public static class GameSearch
    {
        /// <summary>True when the name contains every word, whatever the case, accents or punctuation.</summary>
        public static bool Matches(string name, string search)
        {
            return search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).All(word =>
                CultureInfo.InvariantCulture.CompareInfo.IndexOf(name ?? "", word,
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols) >= 0);
        }
    }
}