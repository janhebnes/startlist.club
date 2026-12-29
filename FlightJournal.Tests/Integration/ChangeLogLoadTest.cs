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
    /// The change log, page by page. Runs against the LocalDB development database. Every test works inside a
    /// TransactionScope that is never completed, so all synthetic data is rolled back.
    /// </summary>
    [TestClass]
    public class ChangeLogLoadTest
    {
        private static readonly DateTime Start = new DateTime(2001, 7, 20, 10, 0, 0);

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
        }

        /// <summary>Save, and forget tracked entities, so later reads go to the database (as a fresh request would).</summary>
        private void SaveAndDetach()
        {
            _db.SaveChanges();
            foreach (var entry in _db.ChangeTracker.Entries().ToList())
                entry.State = EntityState.Detached;
            _counter.Reset();
        }

        private FlightVersionHistory AddChange(DateTime created, Guid? flightId = null, Location from = null, Location to = null,
            Pilot pilot = null, Pilot backseat = null, Pilot payer = null)
        {
            from = from ?? _data.Home;
            pilot = pilot ?? _data.HomePilot;
            return _db.FlightVersions.Add(new FlightVersionHistory
            {
                FlightId = flightId ?? Guid.NewGuid(),
                Created = created,
                State = "Modified",
                Date = created.Date,
                Departure = created,
                Landing = created.AddMinutes(20),
                LandingCount = 1,
                PlaneId = _data.Plane.PlaneId,
                PilotId = pilot.PilotId,
                PilotBackseatId = backseat?.PilotId,
                BetalerId = (payer ?? pilot).PilotId,
                StartTypeId = _data.StartType.StartTypeId,
                StartedFromId = from.LocationId,
                LandedOnId = (to ?? from).LocationId,
                Description = "Test change",
                LastUpdated = created,
                LastUpdatedBy = "test"
            });
        }

        private void AddChanges(int count)
        {
            for (var i = 0; i < count; i++)
                AddChange(Start.AddMinutes(i));
        }

        private ChangeLogPage Load(int? skip = null, int? take = null, int? locationId = null)
        {
            return ChangeLogLoader.Load(_db, _data.HomeFilter, locationId, skip, take);
        }

        private List<ChangeLogPage> AllPages(ReportClubFilter club, int? take = null, int? locationId = null)
        {
            var pages = new List<ChangeLogPage>();
            for (var skip = 0; ; skip = pages.Last().Skip + pages.Last().Take)
            {
                pages.Add(ChangeLogLoader.Load(_db, club, locationId, skip, take));
                if (!pages.Last().HasOlder)
                    return pages;
            }
        }

        private static List<Tuple<Guid, DateTime>> Keys(IEnumerable<FlightVersionHistory> changes)
        {
            return changes.Select(c => Tuple.Create(c.FlightId, c.Created)).ToList();
        }

        private static List<Tuple<Guid, DateTime>> Keys(IEnumerable<ChangeLogPage> pages)
        {
            return Keys(pages.SelectMany(p => p.Changes));
        }

        /// <summary>The change log as one sorted query over all matching changes, without paging.</summary>
        private List<Tuple<Guid, DateTime>> OldLog(ReportClubFilter club, int? locationId = null)
        {
            var all = club.IsUnfiltered;
            var clubId = club.ClubId;
            var clubLocationId = club.LocationId;
            return Keys(_db.FlightVersions.AsNoTracking()
                .Where(s => !locationId.HasValue || (s.LandedOn.LocationId == locationId.Value || s.StartedFrom.LocationId == locationId.Value))
                .Where(f => all
                            || f.StartedFromId == clubLocationId
                            || f.LandedOnId == clubLocationId
                            || (f.Pilot != null && f.Pilot.ClubId == clubId)
                            || (f.PilotBackseat != null && f.PilotBackseat.ClubId == clubId)
                            || (f.Betaler != null && f.Betaler.ClubId == clubId))
                .OrderByDescending(s => s.Created)
                .ToList());
        }

        /// <summary>A change for each of the five ways to belong to the club, then one that belongs to another club.</summary>
        private List<FlightVersionHistory> AddOneOfEachKind()
        {
            var at = Start.AddDays(-1);
            return new List<FlightVersionHistory>
            {
                AddChange(at.AddMinutes(1), from: _data.Home, to: _data.Away, pilot: _data.AwayPilot),
                AddChange(at.AddMinutes(2), from: _data.Away, to: _data.Home, pilot: _data.AwayPilot),
                AddChange(at.AddMinutes(3), from: _data.Away, pilot: _data.HomePilot, payer: _data.AwayPilot),
                AddChange(at.AddMinutes(4), from: _data.Away, pilot: _data.AwayPilot, backseat: _data.HomePilot),
                AddChange(at.AddMinutes(5), from: _data.Away, pilot: _data.AwayPilot, payer: _data.HomePilot),
                AddChange(at.AddMinutes(6), from: _data.Away, pilot: _data.AwayPilot, backseat: _data.AwayPilot2)
            };
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Club_SameChangesInTheSameOrderAsBefore_EachOnce()
        {
            var kinds = AddOneOfEachKind();
            AddChanges(230);
            SaveAndDetach();

            var pages = AllPages(_data.HomeFilter);
            var shown = Keys(pages);

            Assert.AreEqual(3, pages.Count);
            Assert.AreEqual(235, shown.Count);
            CollectionAssert.AreEqual(OldLog(_data.HomeFilter), shown);
            CollectionAssert.IsSubsetOf(Keys(kinds.Take(5)), shown);
            CollectionAssert.DoesNotContain(shown, Keys(kinds).Last());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void NoClub_EveryChangeOnce()
        {
            var kinds = AddOneOfEachKind();
            AddChanges(120);
            SaveAndDetach();

            var shown = Keys(AllPages(ReportClubFilter.Unfiltered));

            CollectionAssert.AreEquivalent(OldLog(ReportClubFilter.Unfiltered), shown);
            CollectionAssert.IsSubsetOf(Keys(kinds), shown);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Location_TakeOffOrLandingThere()
        {
            var kinds = AddOneOfEachKind();
            AddChanges(5);
            SaveAndDetach();

            var pages = AllPages(_data.HomeFilter, locationId: _data.Away.LocationId);

            Assert.AreEqual(_data.Away.LocationId, pages.Single().LocationId);
            CollectionAssert.AreEqual(OldLog(_data.HomeFilter, _data.Away.LocationId), Keys(pages));
            CollectionAssert.AreEquivalent(Keys(kinds.Take(5)), Keys(pages));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void EqualTimes_OverSeveralPages_EachOnce()
        {
            for (var i = 0; i < 250; i++)
                AddChange(Start);
            SaveAndDetach();

            var pages = AllPages(_data.HomeFilter);
            var shown = Keys(pages);

            Assert.AreEqual(3, pages.Count);
            Assert.AreEqual(250, shown.Distinct().Count());
            Assert.AreEqual(250, shown.Count);
            CollectionAssert.AreEquivalent(OldLog(_data.HomeFilter), shown);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Milliseconds_NoChangeIsMissing()
        {
            var flight = Guid.NewGuid();
            foreach (var milliseconds in new[] { 0, 3, 7, 10, 13, 17, 993, 997 })
                AddChange(Start.AddMilliseconds(milliseconds), flight);
            SaveAndDetach();

            var shown = Load().Changes;

            CollectionAssert.AreEqual(new[] { 997, 993, 17, 13, 10, 7, 3, 0 }, shown.Select(c => c.Created.Millisecond).ToList());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void SeveralChangesOfOneFlight_SplitOverTwoPages()
        {
            var flight = Guid.NewGuid();
            for (var i = 0; i < 6; i++)
            {
                AddChange(Start.AddMinutes(2 * i), flight);
                AddChange(Start.AddMinutes(2 * i + 1));
            }
            SaveAndDetach();

            var pages = AllPages(_data.HomeFilter, take: 5);

            CollectionAssert.AreEqual(new[] { 5, 5, 2 }, pages.Select(p => p.Changes.Count).ToList());
            CollectionAssert.AreEqual(OldLog(_data.HomeFilter), Keys(pages));
            Assert.IsTrue(pages.All(p => p.Changes.Any(c => c.FlightId == flight)), "The flight is on every page");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void NoChanges_EmptyPage() => CheckFirstPage(0, 0, false);

        [TestMethod]
        [TestCategory("Integration")]
        public void NinetyNineChanges_AllShown_NoOlderPage() => CheckFirstPage(99, 99, false);

        [TestMethod]
        [TestCategory("Integration")]
        public void ExactlyOnePage_NoOlderPage() => CheckFirstPage(100, 100, false);

        [TestMethod]
        [TestCategory("Integration")]
        public void OneMoreThanAPage_HasOlderPage() => CheckFirstPage(101, 100, true);

        private void CheckFirstPage(int changes, int shown, bool hasOlder)
        {
            AddChanges(changes);
            SaveAndDetach();

            var page = Load();

            Assert.AreEqual(shown, page.Changes.Count);
            Assert.AreEqual(hasOlder, page.HasOlder);
            Assert.AreEqual(0, page.Skip);
            Assert.AreEqual(100, page.Take);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void SkipPastTheEnd_EmptyPage_OneQuery()
        {
            AddChanges(3);
            SaveAndDetach();

            var page = Load(skip: 100);

            Assert.AreEqual(0, page.Changes.Count);
            Assert.IsFalse(page.HasOlder);
            Assert.AreEqual(1, _counter.Count);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void SkipAndTake_AreKeptWithinLimits()
        {
            AddChanges(120);
            SaveAndDetach();

            CheckLimits(-1, -1, 0, 100);
            CheckLimits(-100, 0, 0, 100);
            CheckLimits(1, 101, 1, 100);
            CheckLimits(2, int.MaxValue, 2, 100);
            CheckLimits(3, 10, 3, 10);
            CheckLimits(int.MaxValue, 10, int.MaxValue, 10);
        }

        private void CheckLimits(int skip, int take, int expectedSkip, int expectedTake)
        {
            var page = Load(skip, take);

            Assert.AreEqual(expectedSkip, page.Skip);
            Assert.AreEqual(expectedTake, page.Take);
            CollectionAssert.AreEqual(OldLog(_data.HomeFilter).Skip(expectedSkip).Take(expectedTake).ToList(), Keys(page.Changes));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void TwoQueriesPerPage_AlsoAfterReadingWhatThePageShows()
        {
            AddOneOfEachKind();
            AddChanges(150);
            SaveAndDetach();

            foreach (var club in new[] { _data.HomeFilter, ReportClubFilter.Unfiltered })
            {
                foreach (var skip in new[] { 0, 100 })
                {
                    _counter.Reset();
                    var page = ChangeLogLoader.Load(_db, club, null, skip, null);
                    var shown = page.Changes.Select(c => c.Plane + c.Pilot.Name + c.PilotBackseat?.Name + c.Betaler.Name + c.HasSeparatePayer()
                                                         + c.StartedFrom.Name + c.LandedOn?.Name + c.Description).ToList();

                    Assert.IsTrue(shown.Count > 0);
                    Assert.AreEqual(2, _counter.Count, string.Join("\n---\n", _counter.Commands));
                }
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void FirstQuery_SortsNoTextColumns()
        {
            AddChanges(2);
            SaveAndDetach();

            Load();

            var first = _counter.Commands.First();
            StringAssert.Contains(first, "ORDER BY");
            Assert.IsFalse(first.Contains("Description"), first);
            Assert.IsFalse(first.Contains("LastUpdatedBy"), first);
        }
    }
}
