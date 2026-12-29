using System.Web;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Extensions;

namespace FlightJournal.Web.Models
{
    /// <summary>Single source of truth for what is shown to active members only.</summary>
    public static class MemberAccess
    {
        /// <summary>Signed in and linked to a pilot, in any club, whose membership hasn't ended.</summary>
        public static bool IsActivePilot(HttpContextBase context)
        {
            return context?.User?.Identity != null
                   && context.User.Identity.IsAuthenticated
                   && PilotController.GetCurrentUserPilot(context).PilotId > 0;
        }

        /// <summary>The start list, the flight list, flight details and the change log. Administrators don't need an active pilot.</summary>
        public static bool CanSeeFlightLists(HttpContextBase context)
        {
            return IsActivePilot(context) || (context?.User).IsAdministrator();
        }
    }
}
