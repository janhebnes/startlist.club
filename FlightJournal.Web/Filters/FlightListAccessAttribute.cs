using System;
using System.Globalization;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FlightJournal.Web.Models;

namespace FlightJournal.Web.Filters
{
    /// <summary>What a signed-out visitor gets instead of the page.</summary>
    public enum SignedOutVisitor
    {
        /// <summary>The day report, which is open to everyone, for the club and date in the address.</summary>
        DayReport,
        /// <summary>The sign-in page, which returns to the address afterwards.</summary>
        SignIn
    }

    /// <summary>
    /// Opens an action to those who can see the flight lists (<see cref="MemberAccess.CanSeeFlightLists"/>), or with
    /// <see cref="ToChange"/> to those who can change flights (<see cref="MemberAccess.CanChangeFlights"/>). Someone signed
    /// in without an active pilot gets the page about linking an account, never the sign-in page, so there is no loop.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class FlightListAccessAttribute : AuthorizeAttribute
    {
        public SignedOutVisitor SignedOut { get; set; } = SignedOutVisitor.DayReport;

        /// <summary>Set on every action that changes a flight, and on the forms for it.</summary>
        public bool ToChange { get; set; }

        protected override bool AuthorizeCore(HttpContextBase httpContext)
        {
            return ToChange ? MemberAccess.CanChangeFlights(httpContext) : MemberAccess.CanSeeFlightLists(httpContext);
        }

        protected override void HandleUnauthorizedRequest(AuthorizationContext filterContext)
        {
            if (filterContext.HttpContext.User?.Identity?.IsAuthenticated == true)
                filterContext.Result = new RedirectToRouteResult(new RouteValueDictionary(new { controller = "Error", action = "PilotNotFound" }));
            else if (SignedOut == SignedOutVisitor.SignIn)
                base.HandleUnauthorizedRequest(filterContext);
            else
                filterContext.Result = DayReport(filterContext);
        }

        /// <summary>A temporary redirect, because the visitor may sign in later. Other parts of the address are dropped.</summary>
        private static RedirectToRouteResult DayReport(AuthorizationContext filterContext)
        {
            var route = new RouteValueDictionary(new { controller = "Report", action = "Index" });
            var routeName = "Default";

            var club = filterContext.RouteData.Values["club"] as string;
            if (!string.IsNullOrEmpty(club))
            {
                route["club"] = club;
                routeName = "RootClub";
            }

            // Read as the actions themselves read it
            if (DateTime.TryParse(filterContext.HttpContext.Request.QueryString["date"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                route["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                routeName = route.ContainsKey("club") ? "ReportingClubDate" : "ReportingDate";
            }
            return new RedirectToRouteResult(routeName, route);
        }
    }
}
