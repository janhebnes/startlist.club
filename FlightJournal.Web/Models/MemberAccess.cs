using System;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Web;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Extensions;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.Owin;

namespace FlightJournal.Web.Models
{
    /// <summary>Single source of truth for what is open to active members only.</summary>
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

        /// <summary>
        /// Everything that changes a flight, including the forms and buttons for it. The same people as
        /// <see cref="CanSeeFlightLists"/> today, but a rule of its own, so that opening the lists to more people doesn't
        /// let them change flights.
        /// </summary>
        public static bool CanChangeFlights(HttpContextBase context)
        {
            return IsActivePilot(context) || (context?.User).IsAdministrator();
        }

        /// <summary>
        /// The linked pilot of an account whose membership has ended, or null. The account needs a confirmed address: an
        /// account that signs in by SMS is for active members only.
        /// </summary>
        public static Pilot FormerMember(HttpContextBase context)
        {
            if (context?.User?.Identity == null || !context.User.Identity.IsAuthenticated)
                return null;

            var user = context.GetOwinContext().GetUserManager<ApplicationUserManager>().FindById(context.User.Identity.GetUserId());
            if (user == null || SmsAccount.Is(user) || PilotLinkPolicy.ConfirmedEmail(user) == null
                || !int.TryParse(user.BoundToPilotId, NumberStyles.None, CultureInfo.InvariantCulture, out var pilotId))
                return null;

            using (var db = new FlightContext())
            {
                var pilot = db.Pilots.AsNoTracking().SingleOrDefault(p => p.PilotId == pilotId);
                return pilot?.ExitDate < DateTime.Now ? pilot : null;
            }
        }

        /// <summary>
        /// The text for <see cref="Flight.LastUpdatedBy"/>, never empty for someone who can change flights. Administrators
        /// don't need an active pilot, so theirs may have left or be missing. The user name is an e-mail address and the
        /// text is shown to all members, so it is never used.
        /// </summary>
        public static string ChangedBy(HttpContextBase context)
        {
            var pilot = PilotController.GetCurrentUserPilot(context);
            if (pilot.PilotId > 0)
                return pilot.ToString();

            var userId = context.User.Identity.GetUserId();
            var user = context.GetOwinContext().GetUserManager<ApplicationUserManager>().FindById(userId);
            if (int.TryParse(user?.BoundToPilotId, NumberStyles.None, CultureInfo.InvariantCulture, out var pilotId))
            {
                using (var db = new FlightContext())
                {
                    var formerPilot = db.Pilots.Include(p => p.Club).SingleOrDefault(p => p.PilotId == pilotId);
                    if (formerPilot != null)
                        return formerPilot.ToString();
                }
            }
            return "Administrator " + userId.Substring(0, Math.Min(8, userId.Length));
        }
    }
}
