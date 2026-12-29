using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Data.Entity.Infrastructure.Interception;
using System.IO;
using System.Linq;
using System.Transactions;
using FlightJournal.Web.Models;
using FlightJournal.Web.Models.Report;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SyntheticReportData = FlightJournal.Tests.Integration.ReportLoadTest.SyntheticReportData;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// The flight list, page by page. Runs against the LocalDB development database. Every test works inside a
    /// TransactionScope that is never completed, so all synthetic data is rolled back.
    /// </summary>
    [TestClass]
    public class FlightListTest
    {
        private static readonly DateTime Day = new DateTime(2001, 7, 20);

        private TransactionScope _scope;
        private FlightContext _db;
        private SqlCommandCounter _counter;
        private SyntheticReportData _data;

        [ClassInitialize]
        public static void ClassInitialize(TestContext context)
        {
            // Same database as the RouteFilters tests
            var folder = Directory.GetDirectoryRoot(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\..\\..\\FlightJournal.Web\\App_Data"));
            AppDomain.CurrentDomain.SetData("DataDirectory", folder);
            // Run migrations and seeding outside any test transaction
            using (var db = new FlightContext())
                db.Database.Initialize(false);
        }

        [TestInitialize]
        public void TestInitialize()
        {
            AvailableDatesCache.ResetForTests();
            _scope = new TransactionScope(TransactionScopeOption.RequiresNew,
                new TransactionOptions { IsolationLevel = IsolationLevel.ReadCommitted, Timeout = TimeSpan.FromMinutes(5) });
            _db = new FlightContext();
            _data = SyntheticReportData.Create(_db);
            _counter = new SqlCommandCounter();
            DbInterception.Add(_counter);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            DbInterception.Remove(_counter);
            _db.Dispose();
            _scope.Dispose(); // never completed: rolls back
            AvailableDatesCache.ResetForTests();
        }

        /// <summary>Forget tracked entities, so later reads go to the database (as a fresh request would).</summary>
        private void Detach()
        {
            foreach (var entry in _db.ChangeTracker.Entries().ToList())
                entry.State = EntityState.Detached;
        }

        /// <summary>Home club flights on the date, each with its own departure time.</summary>
        private List<Flight> AddFlights(DateTime date, int count)
        {
            var added = new List<Flight>();
            for (var i = 0; i < count; i++)
            {
                var flight = _data.AddFlight(_db, date, _data.Home, _data.HomePilot, _data.HomePilot2, _data.HomePilot);
                flight.Departure = date.AddHours(8).AddMinutes(i);
                flight.Landing = date.AddHours(8).AddMinutes(i + 20);
                added.Add(flight);
            }
            return added;
        }

        /// <summary>The list as one sorted query over all matching flights, without paging.</summary>
        private List<Guid> OldList(ReportClubFilter club)
        {
            var clubId = club.ClubId;
            var locationId = club.LocationId;
            var all = club.IsUnfiltered;
            return _db.Flights
                .Where(f => all
                            || f.StartedFromId == locationId
                            || f.LandedOnId == locationId
                            || (f.Pilot != null && f.Pilot.ClubId == clubId)
                            || (f.PilotBackseat != null && f.PilotBackseat.ClubId == clubId)
                            || (f.Betaler != null && f.Betaler.ClubId == clubId))
                .OrderByDescending(s => s.Date).ThenByDescending(s => s.Departure ?? DateTime.Now)
                .Select(f => f.FlightId).ToList();
        }

        private List<List<Flight>> AllPages(ReportClubFilter club, IReadOnlyDictionary<DateTime, int> counts = null)
        {
            Detach();
            counts = counts ?? AvailableDatesCache.Get(_db, club);
            var pages = new List<List<Flight>>();
            for (DateTime? before = null; ;)
            {
                var window = FlightListWindow.Find(counts, before);
                pages.Add(ReportDataLoader.LoadFlightList(_db, window, club));
                if (!window.HasOlder)
                    return pages;
                before = window.From;
            }
        }

        /// <summary>Every kind of flight the list must handle, over several pages.</summary>
        private Flight AddMixedFlights()
        {
            var at = Day;
            // Only deleted flights: newer than every counted date, in the middle, and older than every counted date
            foreach (var flight in AddFlights(at.AddDays(1), 2).Concat(AddFlights(at.AddDays(-3), 2)).Concat(AddFlights(at.AddDays(-20), 2)))
                flight.Deleted = flight.Date;

            AddFlights(at, 30);
            var pending = AddFlights(at.AddDays(-1), 31);
            pending[4].Departure = null;
            pending[4].Landing = null;
            AddFlights(at.AddDays(-2), 60)[7].Deleted = at;
            AddFlights(at.AddDays(-5), 10);

            // The five ways a flight can belong to a club, each alone
            var date = at.AddDays(-6);
            var ways = new List<Flight>
            {
                _data.AddFlight(_db, date, _data.Away, _data.HomePilot, null, _data.AwayPilot),
                _data.AddFlight(_db, date, _data.Away, _data.AwayPilot, _data.HomePilot, _data.AwayPilot),
                _data.AddFlight(_db, date, _data.Away, _data.AwayPilot, null, _data.HomePilot),
                _data.AddFlight(_db, date, _data.Home, _data.AwayPilot, null, _data.AwayPilot),
                _data.AddFlight(_db, date, _data.Away, _data.AwayPilot, null, _data.AwayPilot)
            };
            ways[3].LandedOnId = _data.Away.LocationId;
            ways[4].LandedOnId = _data.Home.LocationId;
            for (var i = 0; i < ways.Count; i++)
                ways[i].Departure = date.AddHours(9 + i);

            var other = _data.AddFlight(_db, date, _data.Away, _data.AwayPilot, _data.AwayPilot2, _data.AwayPilot);
            other.Departure = date.AddHours(7);
            _db.SaveChanges();
            return other;
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Club_SameFlightsInTheSameOrderAsBefore_EachOnce()
        {
            var otherClubs = AddMixedFlights();

            var pages = AllPages(_data.HomeFilter);
            var listed = pages.SelectMany(p => p).Select(f => f.FlightId).ToList();

            Assert.IsTrue(pages.Count >= 3, "Several pages expected, got " + pages.Count);
            Assert.AreEqual(2 + 30 + 31 + 60 + 2 + 10 + 5 + 2, listed.Count);
            CollectionAssert.AreEqual(OldList(_data.HomeFilter), listed);
            CollectionAssert.DoesNotContain(listed, otherClubs.FlightId);
            foreach (var pair in pages.Zip(pages.Skip(1), (newer, older) => new { newer, older }))
                Assert.IsTrue(pair.newer.Min(f => f.Date) > pair.older.Max(f => f.Date), "A date is never split");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void AllClubs_EveryFlightOnce()
        {
            var otherClubs = AddMixedFlights();

            var listed = AllPages(ReportClubFilter.Unfiltered).SelectMany(p => p).Select(f => f.FlightId).ToList();

            CollectionAssert.AreEquivalent(OldList(ReportClubFilter.Unfiltered), listed);
            CollectionAssert.Contains(listed, otherClubs.FlightId);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void WithinADate_WithoutDepartureFirst_ThenLatestDeparture()
        {
            var flights = AddFlights(Day, 3);
            flights[0].Departure = null;
            _db.SaveChanges();

            var page = AllPages(_data.HomeFilter).Single();

            CollectionAssert.AreEqual(new[] { flights[0].FlightId, flights[2].FlightId, flights[1].FlightId }, page.Select(f => f.FlightId).ToList());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void AtMostTwoQueriesPerPage_AlsoAfterReadingWhatThePageShows()
        {
            // Masked clubs, so the names have to read each person's club
            _data.HomeClub.MaskPilotIdentityIfUserIsNotLoggedIn = true;
            _data.AwayClub.MaskPilotIdentityIfUserIsNotLoggedIn = true;
            AddFlights(Day, 60);
            _data.AddFlight(_db, Day.AddDays(-1), _data.Home, _data.AwayPilot, _data.HomePilot, _data.AwayPilot2);
            _db.SaveChanges();

            foreach (var club in new[] { _data.HomeFilter, ReportClubFilter.Unfiltered })
            {
                Detach();
                var counts = AvailableDatesCache.Get(_db, club);
                foreach (var before in new DateTime?[] { null, Day })
                {
                    _counter.Reset();
                    var page = ReportDataLoader.LoadFlightList(_db, FlightListWindow.Find(counts, before), club);
                    var shown = page.Select(f => f.Pilot.MaskedName(false) + f.PilotBackseat.MaskedName(false) + f.Betaler.MaskedName(false)
                                                 + f.Pilot.Club.ShortName + f.Plane + f.StartedFrom.Name + f.LandedOn?.Name + f.LandingCount).ToList();

                    Assert.IsTrue(shown.Count > 0);
                    Assert.AreEqual(club.IsUnfiltered ? 1 : 2, _counter.Count, string.Join("\n---\n", _counter.Commands));
                }
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void NoFlights_OneQuery()
        {
            Detach();
            _counter.Reset();

            var page = ReportDataLoader.LoadFlightList(_db, FlightListWindow.Find(new Dictionary<DateTime, int>(), null), _data.HomeFilter);

            Assert.AreEqual(0, page.Count);
            Assert.AreEqual(1, _counter.Count);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void OutdatedCounts_NoFlightIsLost()
        {
            AddFlights(Day, 55);
            AddFlights(Day.AddDays(-2), 55);
            _db.SaveChanges();
            var outdated = AvailableDatesCache.Query(_db, _data.HomeFilter);
            foreach (var days in new[] { 3, 0, -1, -2, -9 })
                AddFlights(Day.AddDays(days), 1)[0].Departure = Day.AddDays(days).AddHours(20);
            _db.SaveChanges();

            var listed = AllPages(_data.HomeFilter, outdated).SelectMany(p => p).Select(f => f.FlightId).ToList();

            Assert.AreEqual(115, listed.Count);
            CollectionAssert.AreEqual(OldList(_data.HomeFilter), listed);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void ForDay_LoadsThatDateOnly()
        {
            AddFlights(Day.AddDays(1), 1);
            var expected = AddFlights(Day, 2).Select(f => f.FlightId).ToList();
            AddFlights(Day.AddDays(-1), 1);
            _db.SaveChanges();
            Detach();

            var page = ReportDataLoader.LoadFlightList(_db, FlightListWindow.ForDay(Day), _data.HomeFilter);

            CollectionAssert.AreEquivalent(expected, page.Select(f => f.FlightId).ToList());
        }
    }
}
