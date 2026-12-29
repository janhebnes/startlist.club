using System;
using System.Web;

namespace FlightJournal.Web.Models
{
    /// <summary>
    /// Single source of truth for names and notes in the reports, and the only way they get into the report views. Members
    /// see them, others see <see cref="HiddenName"/> and no notes. Former members see what they could see as members.
    /// </summary>
    public sealed class ReportNames
    {
        /// <summary>Production follows the earlier setting per club until this date (server time).</summary>
        public static readonly DateTime HiddenFrom = new DateTime(2027, 2, 8);

        private const string HiddenName = "N.N";
        private const string ItemsKey = "ReportNames";

        private readonly bool _hidden;
        private readonly bool _isActivePilot;
        private readonly bool _seesAll;
        private readonly Pilot _former;

        internal ReportNames(bool hidden, bool isActivePilot, bool seesAll, Pilot former)
        {
            _hidden = hidden;
            _isActivePilot = isActivePilot;
            _seesAll = seesAll;
            _former = former?.ExitDate == null ? null : former;
        }

        /// <summary>Every build but production hides names at once.</summary>
        public static bool AreHidden(AppConfig build, DateTime now)
        {
            return build != AppConfig.CFG_RELEASE || now >= HiddenFrom;
        }

        /// <summary>The rule for the person who made the request, found once per request.</summary>
        public static ReportNames For(HttpContextBase context)
        {
            if (!(context.Items[ItemsKey] is ReportNames names))
                context.Items[ItemsKey] = names = Create(context, ApplicationConfiguration.Config, DateTime.Now);
            return names;
        }

        internal static ReportNames Create(HttpContextBase context, AppConfig build, DateTime now)
        {
            var hidden = AreHidden(build, now);
            var seesAll = MemberAccess.CanSeeFlightLists(context);
            return new ReportNames(hidden, MemberAccess.IsActivePilot(context), seesAll,
                hidden && !seesAll ? MemberAccess.FormerMember(context) : null);
        }

        /// <summary>
        /// A former member sees the flights they were on, and up to and including the exit date the flights that a pilot of
        /// the club was on or paid for.
        /// </summary>
        public bool CanSee(Flight flight)
        {
            if (!_hidden || _seesAll)
                return true;
            if (_former == null)
                return false;
            return flight.PilotId == _former.PilotId
                   || flight.PilotBackseatId == _former.PilotId
                   || (IsWhileMember(flight.Date) && (InClub(flight.Pilot) || InClub(flight.PilotBackseat) || InClub(flight.Betaler)));
        }

        /// <summary>
        /// For tables with one row per pilot. A former member sees those of their own club when the period ends no later than
        /// the exit date.
        /// </summary>
        public bool CanSeeTable(int clubId, DateTime lastDay)
        {
            return !_hidden || _seesAll || (_former != null && clubId == _former.ClubId && IsWhileMember(lastDay));
        }

        /// <summary>For tables with one row per pilot. The own row always has a name.</summary>
        public bool CanSeeRow(Pilot pilot, int clubId, DateTime lastDay)
        {
            return CanSeeTable(clubId, lastDay) || (_former != null && pilot.PilotId == _former.PilotId);
        }

        /// <summary>The name to show for someone on the flight; an empty text when there is nobody.</summary>
        public string Name(Pilot pilot, Flight flight)
        {
            return pilot == null ? "" : Text(pilot, CanSee(flight));
        }

        /// <summary>The name to show in a table with one row per pilot.</summary>
        public string RowName(Pilot pilot, int clubId, DateTime lastDay)
        {
            return Text(pilot, CanSeeRow(pilot, clubId, lastDay));
        }

        /// <summary>The flight's note, or nothing.</summary>
        public string Note(Flight flight)
        {
            return CanSee(flight) ? flight.Description : null;
        }

        private string Text(Pilot pilot, bool visible)
        {
            if (!_hidden)
                return pilot.MaskedName(_isActivePilot);
            return visible ? pilot.Name : HiddenName;
        }

        private bool IsWhileMember(DateTime date)
        {
            return _former?.ExitDate != null && date.Date <= _former.ExitDate.Value.Date;
        }

        private bool InClub(Pilot pilot)
        {
            return pilot != null && pilot.ClubId == _former.ClubId;
        }
    }
}
