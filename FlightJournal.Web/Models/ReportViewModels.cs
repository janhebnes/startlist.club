using FlightJournal.Web.Models.Report;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace FlightJournal.Web.Models
{
    public enum ReportSeat { Front, Back }

    /// <summary>A row in a report table with one row per pilot.</summary>
    public sealed class ReportPilotRow
    {
        public ReportPilotRow(string name, IReadOnlyList<Flight> flights)
        {
            Name = name;
            Flights = flights;
        }

        /// <summary>As the viewer may see it, see <see cref="ReportNames"/>.</summary>
        public string Name { get; }

        public IReadOnlyList<Flight> Flights { get; }

        /// <summary>The first flight's; the same for all flights in the logbook tables.</summary>
        public Plane Plane => Flights[0].Plane;

        /// <summary>The first flight's; the same for all flights in the logbook tables.</summary>
        public StartType StartType => Flights[0].StartType;

        public int Starts => Flights.Sum(f => f.LandingCount);
    }

    public class ReportViewModel
    {
        private ReportClubFilter _club = ReportClubFilter.Unfiltered;

        public DateTime Date { get; set; }

        public string FormattedDate { get; set; }

        /// <summary>The days the report covers.</summary>
        public ReportPeriod Period { get; set; }

        public IReadOnlyDictionary<DateTime, int> AvailableDates { get; set; }

        public List<Models.Flight> Flights { get; private set; }

        public List<Models.Flight> ClubFlights { get; private set; }

        public IEnumerable<IGrouping<Club,Flight>> Clubs { get; private set; }

        public List<Models.Location> DistinctLocations { get; set; }

        /// <summary>
        /// Computes everything the report views read from the flights loaded by ReportDataLoader, in memory,
        /// so rendering a report never goes back to the database.
        /// </summary>
        public void Load(List<Flight> flights, ReportClubFilter club)
        {
            _club = club;

            Flights = flights;

            ClubFlights = flights.Where(club.IsClubFlight).ToList();

            // Grouped by id: AsNoTracking gives each flight its own Club instance
            Clubs = ClubFlights.Where(f => f.Deleted == null && f.Pilot != null)
                .GroupBy(f => f.Pilot.ClubId)
                .Select(g => (IGrouping<Club, Flight>)new ClubGrouping(g.First().Pilot.Club, g.ToList()))
                .OrderByDescending(o => o.Count())
                .ToList();

            DistinctLocations = ClubFlights.Select(d => d.StartedFrom)
                .GroupBy(l => l.LocationId)
                .Select(g => g.First())
                .OrderBy(d => d.Name)
                .ToList();
        }

        /// <summary>One row per pilot in the seat.</summary>
        public List<ReportPilotRow> PilotTable(ReportNames names, ReportSeat seat)
        {
            return Rows(names, seat,
                flights => flights.OrderBy(f => InSeat(f, seat).Name),
                f => InSeat(f, seat).PilotId,
                rows => rows.OrderByDescending(r => r.Starts));
        }

        /// <summary>One row per pilot in the seat, plane and start type.</summary>
        public List<ReportPilotRow> LogbookTable(ReportNames names, ReportSeat seat, bool planeFirst)
        {
            return Rows(names, seat,
                flights => planeFirst
                    ? flights.OrderBy(f => f.Plane.RenderName).ThenBy(f => InSeat(f, seat).Name)
                    : flights.OrderBy(f => InSeat(f, seat).Name).ThenBy(f => f.Plane.RenderName),
                f => new { InSeat(f, seat).PilotId, f.Plane.PlaneId, f.StartType.StartTypeId },
                rows => planeFirst
                    ? rows.OrderBy(r => r.Plane.RenderName).ThenByDescending(r => r.Starts)
                    : rows.OrderByDescending(r => r.Starts));
        }

        /// <summary>
        /// The rows sorted by name, or by number of starts when a name is hidden, so the order says nothing about the names.
        /// </summary>
        private List<ReportPilotRow> Rows<TKey>(ReportNames names, ReportSeat seat, Func<IEnumerable<Flight>, IEnumerable<Flight>> byName,
            Func<Flight, TKey> row, Func<IEnumerable<ReportPilotRow>, IEnumerable<ReportPilotRow>> byStarts)
        {
            var clubId = _club.ClubId;
            var lastDay = Period?.EndExclusive.AddDays(-1) ?? DateTime.MaxValue;
            var flights = ClubFlights.Where(f => f.Deleted == null && InSeat(f, seat) != null).ToList();

            var allShown = flights.All(f => names.CanSeeRow(InSeat(f, seat), clubId, lastDay));
            var rows = (allShown ? byName(flights) : flights)
                .GroupBy(row)
                .Select(g => new ReportPilotRow(names.RowName(InSeat(g.First(), seat), clubId, lastDay), g.ToList()));
            return (allShown ? rows : byStarts(rows)).ToList();
        }

        private static Pilot InSeat(Flight flight, ReportSeat seat)
        {
            return seat == ReportSeat.Front ? flight.Pilot : flight.PilotBackseat;
        }

        /// <summary>The number of distinct people in either seat of the club flights matching <paramref name="where"/>.</summary>
        public int DistinctClubPilotCount(Func<Flight, bool> where = null)
        {
            var flights = where == null ? ClubFlights : ClubFlights.Where(where);
            return flights.Select(f => (int?)f.PilotId)
                .Concat(flights.Select(f => f.PilotBackseatId))
                .Where(id => id.HasValue)
                .Distinct()
                .Count();
        }

        private sealed class ClubGrouping : IGrouping<Club, Flight>
        {
            private readonly IReadOnlyList<Flight> _flights;

            public ClubGrouping(Club key, IReadOnlyList<Flight> flights)
            {
                Key = key;
                _flights = flights;
            }

            public Club Key { get; }

            public IEnumerator<Flight> GetEnumerator() => _flights.GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
