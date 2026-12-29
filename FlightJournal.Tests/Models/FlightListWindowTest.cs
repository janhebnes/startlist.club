using System;
using System.Collections.Generic;
using System.Linq;
using FlightJournal.Web.Models.Report;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    /// <summary>How the flight list is divided into pages of whole dates.</summary>
    [TestClass]
    public class FlightListWindowTest
    {
        private static readonly DateTime Newest = new DateTime(2001, 7, 20);

        /// <summary>One date per count, the newest first, one day apart.</summary>
        private static Dictionary<DateTime, int> Counts(params int[] counts)
        {
            return counts.Select((count, i) => new { Date = Newest.AddDays(-i), count }).ToDictionary(x => x.Date, x => x.count);
        }

        private static void AssertWindow(FlightListWindow window, DateTime? from, DateTime? before)
        {
            Assert.AreEqual(from, window.From, "From");
            Assert.AreEqual(before, window.Before, "Before");
            Assert.AreEqual(from.HasValue, window.HasOlder, "HasOlder");
            Assert.AreEqual(before.HasValue, window.HasNewer, "HasNewer");
        }

        [TestMethod]
        public void WholeDates_UntilAtLeastFifty()
        {
            AssertWindow(FlightListWindow.Find(Counts(30, 30, 30), null), Newest.AddDays(-1), null);
            AssertWindow(FlightListWindow.Find(Counts(74, 30), null), Newest, null);
        }

        [TestMethod]
        public void NothingOrFewFlights_OnePageWithoutLimits()
        {
            AssertWindow(FlightListWindow.Find(Counts(), null), null, null);
            AssertWindow(FlightListWindow.Find(Counts(49), null), null, null);
            AssertWindow(FlightListWindow.Find(Counts(20, 20, 9), null), null, null);
        }

        [TestMethod]
        public void ExactlyFifty_IsAFullPage()
        {
            AssertWindow(FlightListWindow.Find(Counts(25, 25, 1), null), Newest.AddDays(-1), null);
            // No older dates remain: the page is open towards older dates
            AssertWindow(FlightListWindow.Find(Counts(25, 25), null), null, null);
        }

        [TestMethod]
        public void Older_CoversEveryDateOnce_AndNewerLeadsBackTheSameWay()
        {
            var counts = Counts(12, 45, 3, 74, 1, 1, 60, 49, 2, 20, 20, 20, 5);
            var pages = new List<FlightListWindow>();
            for (DateTime? before = null; ;)
            {
                var page = FlightListWindow.Find(counts, before);
                pages.Add(page);
                if (!page.HasOlder)
                    break;
                before = page.From;
            }

            Assert.IsTrue(pages.Count > 3);
            foreach (var date in counts.Keys)
                Assert.AreEqual(1, pages.Count(p => Covers(p, date)), date.ToString("yyyy-MM-dd"));
            for (var i = pages.Count - 1; i > 0; i--)
                Assert.AreEqual(pages[i - 1].Before, pages[i].NewerBefore, "Newer than page " + i);
        }

        private static bool Covers(FlightListWindow page, DateTime date)
        {
            return (page.From == null || date >= page.From) && (page.Before == null || date < page.Before);
        }

        [TestMethod]
        public void AnyBefore_NewerMovesForward_SkipsNoDate()
        {
            var counts = Counts(30, 30, 30, 30, 30, 30, 30);
            for (var offset = -12; offset <= 3; offset++)
            {
                DateTime? before = Newest.AddDays(offset);
                for (var steps = 0; before != null; steps++)
                {
                    Assert.IsTrue(steps < 10, "Never reaches the first page from " + Newest.AddDays(offset));
                    var window = FlightListWindow.Find(counts, before);
                    Assert.IsTrue(window.HasNewer);
                    var newer = FlightListWindow.Find(counts, window.NewerBefore);
                    Assert.IsTrue(newer.Before == null || newer.Before > window.Before, "Moves forward");
                    Assert.IsTrue(newer.From == null || newer.From <= window.Before, "Skips no date");
                    before = window.NewerBefore;
                }
            }
        }

        [TestMethod]
        public void BeforeTheFirstFlight_IsAnEmptyLastPage_WithAWayBack()
        {
            var counts = Counts(30, 30, 30);
            var window = FlightListWindow.Find(counts, Newest.AddYears(-1));

            AssertWindow(window, null, Newest.AddYears(-1));
            Assert.IsFalse(counts.Keys.Any(date => Covers(window, date)));
            Assert.AreEqual(Newest.AddDays(-1), window.NewerBefore);
        }

        [TestMethod]
        public void TimeOfDay_IsIgnored()
        {
            Assert.AreEqual(Newest, FlightListWindow.Find(Counts(30, 30), Newest.AddHours(15)).Before);
        }

        [TestMethod]
        public void ForDay_IsThatDateOnly()
        {
            AssertWindow(FlightListWindow.ForDay(Newest.AddHours(3)), Newest, Newest.AddDays(1));
        }
    }
}
