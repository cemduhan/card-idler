using System;

namespace CardIdler.Core
{
    public static class Countdown
    {
        /// <summary>Time left in words, to the nearest minute.</summary>
        public static string Format(TimeSpan left)
        {
            return left < TimeSpan.FromMinutes(1) ? "less than a minute" : $"{left.TotalMinutes:0} min";
        }
    }
}