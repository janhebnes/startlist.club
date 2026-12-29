using System;
using System.Collections.Generic;
using System.Linq;

namespace FlightJournal.Web.Models.Report
{
    /// <summary>One page of the flight list: a range of whole dates. Null means no limit in that direction.</summary>
    public sealed class FlightListWindow
    {
        public const int MinFlights = 50;

        private FlightListWindow() { }

        /// <summary>Inclusive; null on the last page.</summary>
        public DateTime? From { get; private set; }

        /// <summary>Exclusive; null on the first page.</summary>
        public DateTime? Before { get; private set; }

        /// <summary><see cref="Before"/> of the next newer page; null means the first page.</summary>
        public DateTime? NewerBefore { get; private set; }

        public bool HasOlder => From.HasValue;
        public bool HasNewer => Before.HasValue;

        /// <summary>
        /// The page with the newest flights before the date: whole dates until it has at least <paramref name="minFlights"/>.
        /// The counts only decide how long a page is. The first and last page have no outer limit, so following the pages
        /// shows every flight exactly once, even if the counts are out of date.
        /// </summary>
        public static FlightListWindow Find(IReadOnlyDictionary<DateTime, int> counts, DateTime? before, int minFlights = MinFlights)
        {
            var dates = counts.OrderByDescending(c => c.Key).ToList();
            before = before?.Date;
            var window = new FlightListWindow { Before = before, From = LowerLimit(dates, before, minFlights) };

            // Walk the pages from the newest until the one that covers "before"
            if (before.HasValue)
            {
                DateTime? upper = null;
                var lower = LowerLimit(dates, upper, minFlights);
                while (lower.HasValue && lower.Value > before.Value)
                {
                    upper = lower;
                    lower = LowerLimit(dates, upper, minFlights);
                }
                window.NewerBefore = upper;
            }
            return window;
        }

        /// <summary>One date only.</summary>
        public static FlightListWindow ForDay(DateTime date)
        {
            return new FlightListWindow { From = date.Date, Before = date.Date.AddDays(1) };
        }

        /// <summary>The date where the page is full, or null when no older dates with flights remain.</summary>
        private static DateTime? LowerLimit(List<KeyValuePair<DateTime, int>> dates, DateTime? before, int minFlights)
        {
            var older = dates.Where(d => before == null || d.Key < before.Value).ToList();
            var sum = 0;
            for (var i = 0; i < older.Count - 1; i++) // stops before the oldest date, which has nothing older to page to
            {
                sum += older[i].Value;
                if (sum >= minFlights)
                    return older[i].Key;
            }
            return null;
        }
    }
}
