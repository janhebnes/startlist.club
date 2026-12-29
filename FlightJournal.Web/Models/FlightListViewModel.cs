using System;
using System.Collections.Generic;
using System.Linq;
using FlightJournal.Web.Models.Report;

namespace FlightJournal.Web.Models
{
    /// <summary>One page of the flight list.</summary>
    public class FlightListViewModel
    {
        public FlightListViewModel(string title, FlightListWindow window, IEnumerable<Flight> flights)
        {
            Title = title;
            Window = window;
            // GroupBy keeps the order of the flights
            Days = flights.GroupBy(f => f.Date.Date).Select(g => new FlightListDay(g.Key, g.ToList())).ToList();
        }

        public string Title { get; }
        public FlightListWindow Window { get; }
        public IReadOnlyList<FlightListDay> Days { get; }
    }

    public class FlightListDay
    {
        public FlightListDay(DateTime date, IReadOnlyList<Flight> flights)
        {
            Date = date;
            Flights = flights;
        }

        public DateTime Date { get; }

        /// <summary>Deleted flights included.</summary>
        public IReadOnlyList<Flight> Flights { get; }

        /// <summary>Counted like the numbers on the start list and the day page: every landing, without deleted flights.</summary>
        public int Starts => Flights.Where(f => !f.Deleted.HasValue).Sum(f => f.LandingCount);
    }
}
