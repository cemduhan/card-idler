using System;
using System.Collections.Generic;
using System.Linq;

namespace CardIdler.Core
{
    /// <summary>Totals from the drop history.</summary>
    public sealed class DropStats
    {
        /// <summary>One lucky or unlucky card says little, so there is no average before this many.</summary>
        public const int EnoughTimedCards = 5;

        public int Today { get; private set; }
        /// <summary>Today and the six days before it.</summary>
        public int LastWeek { get; private set; }
        public int Total { get; private set; }
        /// <summary>Cards that dropped while their game was idled alone and watched.</summary>
        public int TimedCards { get; private set; }
        /// <summary>When the first card was recorded.</summary>
        public DateTimeOffset? Since { get; private set; }
        /// <summary>Null until enough cards are timed.</summary>
        public double? MinutesPerCard { get; private set; }

        /// <summary>
        /// waitingMinutes is idle time that hasn't given a card yet. Leaving it out would make cards
        /// look faster than they are.
        /// </summary>
        public DropStats(IEnumerable<DropRecord> records, double waitingMinutes, DateTimeOffset now)
        {
            double timedMinutes = waitingMinutes;
            foreach (DropRecord record in records)
            {
                int daysAgo = (now.Date - record.Time.ToOffset(now.Offset).Date).Days;
                if (daysAgo == 0) Today += record.Cards;
                if (daysAgo >= 0 && daysAgo < 7) LastWeek += record.Cards;
                Total += record.Cards;
                if (Since == null || record.Time < Since) Since = record.Time;
                if (!record.Timed) continue;
                TimedCards += record.Cards;
                timedMinutes += record.Minutes;
            }
            if (TimedCards >= EnoughTimedCards) MinutesPerCard = timedMinutes / TimedCards;
        }

        /// <summary>Cards on each of the last days, oldest first. The last one is today.</summary>
        public static int[] CardsPerDay(IEnumerable<DropRecord> records, int days, DateTimeOffset now)
        {
            var cards = new int[days];
            foreach (DropRecord record in records)
            {
                int daysAgo = (now.Date - record.Time.ToOffset(now.Offset).Date).Days;
                if (daysAgo >= 0 && daysAgo < days) cards[days - 1 - daysAgo] += record.Cards;
            }
            return cards;
        }

        public static string FormatTime(double minutes)
        {
            if (minutes < 2 * 60) return $"{minutes:0} min";
            if (minutes < 48 * 60) return $"{minutes / 60:0} h";
            return $"{minutes / (24 * 60):0} days";
        }
    }
}