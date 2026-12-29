using System;
using System.Collections.Generic;
using System.Linq;
using FlightJournal.Web;
using FlightJournal.Web.Extensions;
using FlightJournal.Web.Models;
using FlightJournal.Web.Models.Report;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    /// <summary>Who sees names and notes in the reports, from which date, and the tables with one row per pilot.</summary>
    [TestClass]
    public class ReportNamesTest
    {
        private static readonly DateTime LastSecond = new DateTime(2027, 2, 7, 23, 59, 59);
        private static readonly DateTime Midnight = new DateTime(2027, 2, 8);
        private static readonly DateTime Exit = new DateTime(2020, 3, 15);

        private const string LongNote = "Aerotow to 900 m, then a very long remark that ends with secretword";

        private readonly Location _field = new Location { LocationId = 1, Name = "Testfield" };
        private readonly StartType _winch = new StartType { StartTypeId = 1, ShortName = "S" };
        private readonly StartType _tow = new StartType { StartTypeId = 2, ShortName = "F" };
        private readonly Plane _planeA = new Plane { PlaneId = 1, CompetitionId = "AA", Registration = "OY-AAA" };
        private readonly Plane _planeB = new Plane { PlaneId = 2, CompetitionId = "BB", Registration = "OY-BBB" };
        private Club _club;
        private Club _otherClub;
        private Pilot _anna, _bo, _carl, _guest, _guest2;

        [TestInitialize]
        public void TestInitialize()
        {
            _club = new Club { ClubId = 1, ShortName = "ONE", Name = "Club one", LocationId = 1 };
            _otherClub = new Club { ClubId = 2, ShortName = "TWO", Name = "Club two", LocationId = 2 };
            _anna = NewPilot(10, "Anna Testpilot", _club);
            _bo = NewPilot(11, "Bo Testpilot", _club);
            _carl = NewPilot(12, "Carl Testpilot", _club);
            _guest = NewPilot(20, "Dorte Guest", _otherClub);
            _guest2 = NewPilot(21, "Erik Guest", _otherClub);
        }

        private static Pilot NewPilot(int id, string name, Club club)
        {
            return new Pilot { PilotId = id, Name = name, ClubId = club.ClubId, Club = club, MemberId = "M47" + id, UnionId = "U81" + id };
        }

        private Flight NewFlight(DateTime date, Pilot pilot, Pilot backseat = null, Pilot payer = null, Plane plane = null,
            StartType startType = null, int starts = 1, int minutes = 10, string note = null)
        {
            payer = payer ?? pilot;
            return new Flight
            {
                FlightId = Guid.NewGuid(),
                Date = date,
                Departure = date.AddHours(10),
                Landing = date.AddHours(10).AddMinutes(minutes),
                Pilot = pilot, PilotId = pilot.PilotId,
                PilotBackseat = backseat, PilotBackseatId = backseat?.PilotId,
                Betaler = payer, BetalerId = payer.PilotId,
                Plane = plane ?? _planeA, PlaneId = (plane ?? _planeA).PlaneId,
                StartType = startType ?? _winch,
                StartedFrom = _field, StartedFromId = 1,
                LandingCount = starts,
                Description = note
            };
        }

        private static ReportNames SignedOut(AppConfig build, DateTime now)
        {
            return ReportNames.Create(MemberAccessTest.Request(signedIn: false), build, now);
        }

        private static ReportNames SignedOut() => SignedOut(AppConfig.CFG_RELEASE, Midnight);

        private static ReportNames Member(AppConfig build, DateTime now)
        {
            return ReportNames.Create(MemberAccessTest.Request(signedIn: true, pilot: MemberAccessTest.ActivePilot), build, now);
        }

        private ReportNames Former(DateTime? exitDate = null)
        {
            _anna.ExitDate = exitDate ?? Exit;
            return new ReportNames(hidden: true, isActivePilot: false, seesAll: false, former: _anna);
        }

        private ReportViewModel Report(ReportPeriod period, ReportClubFilter club, IEnumerable<Flight> flights)
        {
            var report = new ReportViewModel { Period = period };
            report.Load(flights.OrderBy(f => f.Departure).ToList(), club);
            return report;
        }

        private static List<List<ReportPilotRow>> AllTables(ReportViewModel report, ReportNames names)
        {
            return new[] { ReportSeat.Front, ReportSeat.Back }.SelectMany(seat => new[]
            {
                report.PilotTable(names, seat),
                report.LogbookTable(names, seat, planeFirst: true),
                report.LogbookTable(names, seat, planeFirst: false)
            }).ToList();
        }

        // ---- The date

        [TestMethod]
        public void Production_hides_from_midnight_on_the_date()
        {
            Assert.AreEqual(Midnight, ReportNames.HiddenFrom);
            Assert.IsFalse(ReportNames.AreHidden(AppConfig.CFG_RELEASE, LastSecond));
            Assert.IsTrue(ReportNames.AreHidden(AppConfig.CFG_RELEASE, Midnight));
            Assert.IsTrue(ReportNames.AreHidden(AppConfig.CFG_RELEASE, Midnight.AddYears(5)));
        }

        [TestMethod]
        public void Every_other_build_hides_at_any_time()
        {
            foreach (var build in Enum.GetValues(typeof(AppConfig)).Cast<AppConfig>().Where(b => b != AppConfig.CFG_RELEASE).Concat(new[] { (AppConfig)99 }))
                foreach (var now in new[] { new DateTime(2020, 1, 1), LastSecond, Midnight })
                    Assert.IsTrue(ReportNames.AreHidden(build, now), $"{build} {now}");
        }

        [TestMethod]
        public void The_date_decides_what_a_signed_out_visitor_gets()
        {
            var flight = NewFlight(Exit, _anna, _bo, _guest, note: LongNote);

            var before = SignedOut(AppConfig.CFG_RELEASE, LastSecond);
            Assert.AreEqual("Anna Testpilot", before.Name(flight.Pilot, flight));
            Assert.AreEqual(LongNote, before.Note(flight));

            var after = SignedOut(AppConfig.CFG_RELEASE, Midnight);
            Assert.AreEqual("N.N", after.Name(flight.Pilot, flight));
            Assert.IsTrue(string.IsNullOrEmpty(after.Note(flight)));

            var demo = SignedOut(AppConfig.CFG_DEMO, LastSecond);
            Assert.AreEqual("N.N", demo.Name(flight.Pilot, flight));
            Assert.IsTrue(string.IsNullOrEmpty(demo.Note(flight)));
        }

        /// <summary>What the views did before, written out: the same names, notes, rows and order until the date.</summary>
        [TestMethod]
        public void Before_the_date_production_shows_exactly_the_same_as_until_now()
        {
            foreach (var setting in new[] { false, true })
                foreach (var isPilot in new[] { false, true })
                {
                    _club.MaskPilotIdentityIfUserIsNotLoggedIn = setting;
                    _otherClub.MaskPilotIdentityIfUserIsNotLoggedIn = false;
                    var names = isPilot ? Member(AppConfig.CFG_RELEASE, LastSecond) : SignedOut(AppConfig.CFG_RELEASE, LastSecond);
                    foreach (var club in new[] { ReportClubFilter.From(_club), ReportClubFilter.Unfiltered })
                    {
                        var report = Report(ReportPeriod.ForMonth(2020, 3), club, MixedFlights());
                        var info = $"setting {setting}, pilot {isPilot}, club {club.ShortName}: ";

                        foreach (var f in report.Flights)
                        {
                            foreach (var p in new[] { f.Pilot, f.PilotBackseat, f.Betaler })
                                Assert.AreEqual(p.MaskedName(isPilot), names.Name(p, f), info);
                            Assert.AreEqual(f.Description, names.Note(f), info);
                        }

                        var flights = report.ClubFlights;
                        Same(info + "front", report.PilotTable(names, ReportSeat.Front),
                            from c in flights.OrderBy(d => d.Pilot.Name)
                            group c by new { c.Pilot.PilotId } into g
                            select Row(g.First().Pilot.MaskedName(isPilot), null, null, g));
                        Same(info + "back", report.PilotTable(names, ReportSeat.Back),
                            from c in flights.Where(d => d.PilotBackseat != null).OrderBy(d => d.PilotBackseat.Name)
                            group c by new { c.PilotBackseat.PilotId } into g
                            select Row(g.First().PilotBackseat.MaskedName(isPilot), null, null, g));
                        Same(info + "plane, front", report.LogbookTable(names, ReportSeat.Front, planeFirst: true),
                            from c in flights.OrderBy(f => f.Plane.RenderName).ThenBy(f => f.Pilot.Name)
                            where c.Deleted == null
                            group c by new { c.Plane.PlaneId, c.Pilot.PilotId, c.StartType.StartTypeId } into g
                            select Row(g.First().Pilot.MaskedName(isPilot), g.First().Plane, g.First().StartType, g));
                        Same(info + "plane, back", report.LogbookTable(names, ReportSeat.Back, planeFirst: true),
                            from c in flights.OrderBy(d => d.Plane.RenderName).ThenBy(d => d.PilotBackseat?.Name)
                            where c.PilotBackseat != null && c.Deleted == null
                            group c by new { c.Plane.PlaneId, c.PilotBackseat.PilotId, c.StartType.StartTypeId } into g
                            select Row(g.First().PilotBackseat.MaskedName(isPilot), g.First().Plane, g.First().StartType, g));
                        Same(info + "front, plane", report.LogbookTable(names, ReportSeat.Front, planeFirst: false),
                            from c in flights.OrderBy(d => d.Pilot.Name).ThenBy(d => d.Plane.RenderName)
                            where c.Deleted == null
                            group c by new { c.Pilot.PilotId, c.Plane.PlaneId, c.StartType.StartTypeId } into g
                            select Row(g.First().Pilot.MaskedName(isPilot), g.First().Plane, g.First().StartType, g));
                        Same(info + "back, plane", report.LogbookTable(names, ReportSeat.Back, planeFirst: false),
                            from c in flights.OrderBy(p => p.PilotBackseat?.Name).ThenBy(d => d.Plane.RenderName)
                            where c.PilotBackseat != null && c.Deleted == null
                            group c by new { c.PilotBackseat.PilotId, c.Plane.PlaneId, c.StartType.StartTypeId } into g
                            select Row(g.First().PilotBackseat.MaskedName(isPilot), g.First().Plane, g.First().StartType, g));
                    }
                }
        }

        private static string Row(string name, Plane plane, StartType startType, IEnumerable<Flight> flights)
        {
            return $"{name}|{plane?.PlaneId}|{startType?.StartTypeId}|{string.Join(",", flights.Select(f => f.FlightId))}";
        }

        private static void Same(string table, List<ReportPilotRow> actual, IEnumerable<string> expected)
        {
            var before = expected.ToList();
            Assert.IsTrue(before.Count > 1, table + ": too few rows to compare");
            // The tables of month and year have no plane
            var withPlane = !before[0].Contains("||");
            CollectionAssert.AreEqual(before, actual.Select(r => Row(r.Name, withPlane ? r.Plane : null, withPlane ? r.StartType : null, r.Flights)).ToList(), table);
        }

        /// <summary>Flights where neither the names, the planes nor the number of starts are in order.</summary>
        private List<Flight> MixedFlights()
        {
            var day = new DateTime(2020, 3, 1);
            return new List<Flight>
            {
                NewFlight(day, _carl, _anna, plane: _planeB, startType: _tow, note: LongNote),
                NewFlight(day.AddDays(1), _anna, _guest, plane: _planeB, starts: 2),
                NewFlight(day.AddDays(2), _bo, _anna, plane: _planeA, note: "short secretword"),
                NewFlight(day.AddDays(3), _guest, _bo, _carl, _planeA, _tow),
                NewFlight(day.AddDays(4), _anna, null, plane: _planeA, starts: 5),
                NewFlight(day.AddDays(5), _carl, _guest2, plane: _planeA),
                NewFlight(day.AddDays(6), _carl, _guest2, plane: _planeA, starts: 3),
                NewFlight(day.AddDays(7), _guest2, null, plane: _planeB)
            };
        }

        // ---- Who sees names

        [TestMethod]
        public void Signed_out_visitor_sees_no_names_and_no_notes()
        {
            var flight = NewFlight(Exit, _anna, _bo, _guest, note: "short");
            var names = SignedOut();

            Assert.IsFalse(names.CanSee(flight));
            foreach (var pilot in new[] { _anna, _bo, _guest })
                Assert.AreEqual("N.N", names.Name(pilot, flight));
            Assert.IsTrue(string.IsNullOrEmpty(names.Note(flight)));
        }

        [TestMethod]
        public void An_empty_seat_gives_no_text()
        {
            var flight = NewFlight(Exit, _anna);

            Assert.AreEqual("", SignedOut().Name(null, flight));
            Assert.AreEqual("", SignedOut(AppConfig.CFG_RELEASE, LastSecond).Name(null, flight));
            Assert.AreEqual("", Member(AppConfig.CFG_RELEASE, Midnight).Name(null, flight));
        }

        [TestMethod]
        public void Active_pilot_sees_names_and_notes_in_every_club()
        {
            var names = Member(AppConfig.CFG_RELEASE, Midnight); // a pilot in a third club
            var flight = NewFlight(Exit, _anna, _guest, _bo, note: LongNote);

            Assert.IsTrue(names.CanSee(flight));
            Assert.AreEqual("Anna Testpilot", names.Name(_anna, flight));
            Assert.AreEqual("Dorte Guest", names.Name(_guest, flight));
            Assert.AreEqual(LongNote, names.Note(flight));
            foreach (var club in new[] { ReportClubFilter.From(_club), ReportClubFilter.From(_otherClub), ReportClubFilter.Unfiltered })
                Assert.IsFalse(AllTables(Report(ReportPeriod.ForYear(2020), club, MixedFlights()), names).SelectMany(t => t).Any(r => r.Name == "N.N"));
        }

        [TestMethod]
        public void Administrator_without_a_pilot_sees_names()
        {
            var request = MemberAccessTest.Request(signedIn: true, pilot: MemberAccessTest.NoPilot, role: "Administrator");
            var names = ReportNames.Create(request, AppConfig.CFG_RELEASE, Midnight);

            Assert.AreEqual("Anna Testpilot", names.Name(_anna, NewFlight(Exit, _anna)));
        }

        [TestMethod]
        public void The_viewer_is_found_once_per_request()
        {
            var request = MemberAccessTest.Request(signedIn: true, pilot: MemberAccessTest.ActivePilot);

            Assert.AreSame(ReportNames.For(request), ReportNames.For(request));
        }

        // ---- Former members, one flight

        [TestMethod]
        public void Former_member_sees_the_flights_of_the_club_up_to_and_including_the_exit_date()
        {
            var names = Former(Exit.AddHours(12));

            foreach (var flightOnly in new Func<DateTime, Flight>[]
            {
                d => NewFlight(d, _bo, note: "note"),
                d => NewFlight(d, _guest, _bo, _guest, note: "note"),
                d => NewFlight(d, _guest, null, _bo, note: "note")
            })
            {
                foreach (var date in new[] { Exit.AddDays(-1), Exit })
                {
                    var flight = flightOnly(date);
                    Assert.IsTrue(names.CanSee(flight), date.ToString("d"));
                    Assert.AreEqual("Bo Testpilot", names.Name(_bo, flight));
                    Assert.AreEqual("note", names.Note(flight));
                }
                var later = flightOnly(Exit.AddDays(1));
                Assert.IsFalse(names.CanSee(later));
                Assert.AreEqual("N.N", names.Name(_bo, later));
                Assert.IsTrue(string.IsNullOrEmpty(names.Note(later)));
            }
        }

        [TestMethod]
        public void Former_member_does_not_see_the_flights_of_other_clubs()
        {
            Assert.IsFalse(Former().CanSee(NewFlight(Exit.AddDays(-1), _guest, _guest2)));
        }

        [TestMethod]
        public void Former_member_sees_flights_in_either_seat_on_any_date_and_in_any_club()
        {
            var names = Former();
            var annaAsGuest = NewPilot(_anna.PilotId, _anna.Name, _otherClub);

            foreach (var date in new[] { Exit.AddDays(-1), Exit.AddYears(3) })
            {
                Assert.IsTrue(names.CanSee(NewFlight(date, annaAsGuest, _guest)));
                Assert.IsTrue(names.CanSee(NewFlight(date, _guest, annaAsGuest)));
            }
        }

        [TestMethod]
        public void Former_member_who_only_paid_after_leaving_does_not_see_the_flight()
        {
            Assert.IsFalse(Former().CanSee(NewFlight(Exit.AddDays(1), _guest, null, _anna)));
        }

        // ---- Former members, tables

        [TestMethod]
        public void Former_member_sees_the_tables_of_the_club_when_the_period_ends_no_later_than_the_exit_date()
        {
            var march = ReportPeriod.ForMonth(2020, 3);
            var year = ReportPeriod.ForYear(2020);
            foreach (var c in new[]
            {
                new { Period = march, Exit = new DateTime(2020, 3, 30), Visible = false },
                new { Period = march, Exit = new DateTime(2020, 3, 31), Visible = true },
                new { Period = march, Exit = new DateTime(2020, 4, 1), Visible = true },
                new { Period = year, Exit = new DateTime(2020, 12, 30), Visible = false },
                new { Period = year, Exit = new DateTime(2020, 12, 31), Visible = true },
                new { Period = year, Exit = new DateTime(2021, 1, 1), Visible = true }
            })
            {
                var names = Former(c.Exit);
                foreach (var table in AllTables(Report(c.Period, ReportClubFilter.From(_club), MixedFlights()), names))
                    Assert.AreEqual(!c.Visible, table.Any(r => r.Name == "N.N"), $"{c.Period.Kind}, exit {c.Exit:d}");
            }
        }

        [TestMethod]
        public void Former_member_always_sees_the_own_row_and_nobody_else_in_other_tables()
        {
            var names = Former(new DateTime(2020, 3, 2));
            foreach (var club in new[] { ReportClubFilter.From(_club), ReportClubFilter.From(_otherClub), ReportClubFilter.Unfiltered })
            {
                var report = Report(ReportPeriod.ForMonth(2020, 3), club, MixedFlights());
                foreach (var seat in new[] { ReportSeat.Front, ReportSeat.Back })
                    foreach (var row in report.PilotTable(names, seat))
                    {
                        var pilot = seat == ReportSeat.Front ? row.Flights[0].Pilot : row.Flights[0].PilotBackseat;
                        Assert.AreEqual(pilot == _anna ? "Anna Testpilot" : "N.N", row.Name);
                    }
            }
        }

        [TestMethod]
        public void Former_member_sees_no_other_names_in_the_tables_of_another_club_or_all_clubs()
        {
            var names = Former(new DateTime(2030, 1, 1));
            foreach (var club in new[] { ReportClubFilter.From(_otherClub), ReportClubFilter.Unfiltered })
                foreach (var row in AllTables(Report(ReportPeriod.ForYear(2020), club, MixedFlights()), names).SelectMany(t => t))
                    Assert.IsTrue(row.Name == "N.N" || row.Name == "Anna Testpilot", row.Name);
        }

        [TestMethod]
        public void Tables_without_a_known_period_are_hidden_for_a_former_member()
        {
            var report = Report(null, ReportClubFilter.From(_club), MixedFlights());

            Assert.IsTrue(report.PilotTable(Former(), ReportSeat.Front).Any(r => r.Name == "N.N"));
        }

        // ---- Order

        [TestMethod]
        public void Tables_are_sorted_by_name_when_all_names_are_shown()
        {
            var report = Report(ReportPeriod.ForMonth(2020, 3), ReportClubFilter.From(_club), MixedFlights());
            var names = Member(AppConfig.CFG_RELEASE, Midnight);

            CollectionAssert.AreEqual(new[] { "Anna Testpilot", "Bo Testpilot", "Carl Testpilot", "Dorte Guest" },
                report.PilotTable(names, ReportSeat.Front).Select(r => r.Name).ToList());
        }

        [TestMethod]
        public void Tables_are_sorted_by_number_of_starts_when_a_name_is_hidden()
        {
            var report = Report(ReportPeriod.ForMonth(2020, 3), ReportClubFilter.From(_club), MixedFlights());
            var names = SignedOut();

            // Anna 7, Carl 5, then Bo and Dorte with 1 each in the order of the flights
            CollectionAssert.AreEqual(new[] { 10, 12, 11, 20 }, report.PilotTable(names, ReportSeat.Front).Select(r => r.Flights[0].PilotId).ToList());

            foreach (var seat in new[] { ReportSeat.Front, ReportSeat.Back })
            {
                var pilotFirst = report.LogbookTable(names, seat, planeFirst: false).Select(Starts).ToList();
                CollectionAssert.AreEqual(pilotFirst.OrderByDescending(s => s).ToList(), pilotFirst);

                var planeFirst = report.LogbookTable(names, seat, planeFirst: true);
                CollectionAssert.AreEqual(planeFirst.OrderBy(r => r.Plane.RenderName).ThenByDescending(Starts).ToList(), planeFirst);
                Assert.AreEqual(2, planeFirst.Select(r => r.Plane.PlaneId).Distinct().Count());
            }
        }

        private static int Starts(ReportPilotRow row) => row.Flights.Sum(f => f.LandingCount);

        [TestMethod]
        public void The_order_says_nothing_about_the_hidden_names()
        {
            var report = Report(ReportPeriod.ForMonth(2020, 3), ReportClubFilter.From(_club), MixedFlights());
            var before = AllTables(report, SignedOut()).Select(t => t.Select(r => Row(r.Name, r.Plane, r.StartType, r.Flights)).ToList()).ToList();

            var pilots = new[] { _anna, _bo, _carl, _guest, _guest2 };
            var swapped = pilots.Select(p => p.Name).Reverse().ToList();
            for (var i = 0; i < pilots.Length; i++)
                pilots[i].Name = swapped[i];
            var after = AllTables(report, SignedOut()).Select(t => t.Select(r => Row(r.Name, r.Plane, r.StartType, r.Flights)).ToList()).ToList();

            for (var i = 0; i < before.Count; i++)
                CollectionAssert.AreEqual(before[i], after[i]);
        }

        [TestMethod]
        public void Hiding_names_does_not_change_the_number_of_rows_or_the_totals()
        {
            foreach (var club in new[] { ReportClubFilter.From(_club), ReportClubFilter.Unfiltered })
            {
                var report = Report(ReportPeriod.ForMonth(2020, 3), club, MixedFlights());
                var shown = AllTables(report, Member(AppConfig.CFG_RELEASE, Midnight));
                var hidden = AllTables(report, SignedOut());
                for (var i = 0; i < shown.Count; i++)
                {
                    Assert.AreEqual(shown[i].Count, hidden[i].Count);
                    CollectionAssert.AreEquivalent(shown[i].Select(r => Row("", r.Plane, r.StartType, r.Flights)).ToList(),
                        hidden[i].Select(r => Row("", r.Plane, r.StartType, r.Flights)).ToList());
                }
            }
        }

        // ---- Nothing personal in the texts

        [TestMethod]
        public void No_name_number_or_note_comes_out_for_a_signed_out_visitor()
        {
            var names = SignedOut();
            foreach (var setting in new[] { false, true })
            {
                _club.MaskPilotIdentityIfUserIsNotLoggedIn = setting;
                foreach (var club in new[] { ReportClubFilter.From(_club), ReportClubFilter.Unfiltered })
                    foreach (var period in new[] { ReportPeriod.ForDay(new DateTime(2020, 3, 1)), ReportPeriod.ForMonth(2020, 3), ReportPeriod.ForYear(2020) })
                    {
                        var report = Report(period, club, MixedFlights().Where(f => f.Date < period.EndExclusive));
                        var texts = report.Flights.SelectMany(f => new[] { names.Name(f.Pilot, f), names.Name(f.PilotBackseat, f), names.Name(f.Betaler, f), names.Note(f) })
                            .Concat(AllTables(report, names).SelectMany(t => t).Select(r => r.Name));
                        var all = string.Join("\n", texts);

                        StringAssert.Contains(all, "N.N");
                        foreach (var personal in new[] { _anna, _bo, _carl, _guest, _guest2 }.SelectMany(p => new[] { p.Name, p.MemberId, p.UnionId })
                            .Concat(new[] { "Testpilot", "Guest", "Aerotow", "secretword" }))
                            Assert.IsFalse(all.Contains(personal), personal);
                    }
            }
        }
    }
}
