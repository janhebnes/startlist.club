using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FakeItEasy;
using FlightJournal.Tests.Models;
using FlightJournal.Web;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Filters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Filters
{
    [TestClass]
    public class FlightListAccessAttributeTest
    {
        private static ActionResult Run(FlightListAccessAttribute filter, HttpContextBase context, string club = null, string date = null)
        {
            var routeData = new RouteData();
            routeData.Values["controller"] = "Flight";
            routeData.Values["action"] = "Grid";
            if (club != null)
                routeData.Values["club"] = club;
            return Run(filter, context, routeData, date);
        }

        private static ActionResult Run(FlightListAccessAttribute filter, HttpContextBase context, RouteData routeData, string date)
        {
            var query = new NameValueCollection { { "skip", "60" }, { "locationid", "5" } };
            if (date != null)
                query["date"] = date;
            A.CallTo(() => context.Request.QueryString).Returns(query);

            var controllerContext = new ControllerContext(context, routeData, A.Fake<ControllerBase>());
            var filterContext = new AuthorizationContext(controllerContext, A.Fake<ActionDescriptor>());
            filter.OnAuthorization(filterContext);
            return filterContext.Result;
        }

        private static HttpContextBase SignedOut => MemberAccessTest.Request(signedIn: false);

        private static void AssertRoute(ActionResult result, string club, string date)
        {
            var redirect = result as RedirectToRouteResult;
            Assert.IsNotNull(redirect, "Expected a redirect, got " + (result?.GetType().Name ?? "nothing"));
            Assert.IsFalse(redirect.Permanent, "The visitor may sign in later, so the redirect must not be remembered");
            Assert.AreEqual("Report", redirect.RouteValues["controller"]);
            Assert.AreEqual("Index", redirect.RouteValues["action"]);
            Assert.AreEqual(club, redirect.RouteValues["club"]);
            Assert.AreEqual(date, redirect.RouteValues["date"]);
            Assert.IsFalse(redirect.RouteValues.ContainsKey("skip") || redirect.RouteValues.ContainsKey("locationid"));
        }

        private static void AssertPilotNotFound(ActionResult result)
        {
            var redirect = result as RedirectToRouteResult;
            Assert.IsNotNull(redirect, "Expected a redirect, got " + (result?.GetType().Name ?? "nothing"));
            Assert.IsFalse(redirect.Permanent);
            Assert.AreEqual("Error", redirect.RouteValues["controller"]);
            Assert.AreEqual("PilotNotFound", redirect.RouteValues["action"]);
        }

        [TestMethod]
        public void Signed_out_goes_to_the_day_report_of_the_club()
        {
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut, club: "ØSF"), "ØSF", null);
        }

        [TestMethod]
        public void Signed_out_with_a_date_goes_to_the_day_report_of_that_date()
        {
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut, club: "ØSF", date: "2014-06-21"), "ØSF", "2014-06-21");
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut, club: "ØSF", date: "06/21/2014 00:00:00"), "ØSF", "2014-06-21");
        }

        [TestMethod]
        public void Signed_out_without_a_club_goes_to_the_common_day_report()
        {
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut), null, null);
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut, date: "2014-06-21"), null, "2014-06-21");
        }

        [TestMethod]
        public void Signed_out_with_an_unreadable_date_goes_to_the_latest_day_report()
        {
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut, club: "ØSF", date: "abc"), "ØSF", null);
            AssertRoute(Run(new FlightListAccessAttribute(), SignedOut, club: "ØSF", date: ""), "ØSF", null);
        }

        [TestMethod]
        public void Signed_out_goes_to_sign_in_when_the_action_asks_for_it()
        {
            var filter = new FlightListAccessAttribute { SignedOut = SignedOutVisitor.SignIn };

            Assert.IsInstanceOfType(Run(filter, SignedOut, club: "ØSF"), typeof(HttpUnauthorizedResult));
        }

        [TestMethod]
        public void Signed_in_without_a_pilot_goes_to_the_page_about_linking_an_account()
        {
            foreach (var signedOut in new[] { SignedOutVisitor.DayReport, SignedOutVisitor.SignIn })
            {
                var filter = new FlightListAccessAttribute { SignedOut = signedOut };
                AssertPilotNotFound(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.NoPilot), club: "ØSF"));
                AssertPilotNotFound(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.NoPilot, "Manager"), club: "ØSF"));
            }
        }

        [TestMethod]
        public void Active_pilot_and_administrator_get_the_page()
        {
            foreach (var signedOut in new[] { SignedOutVisitor.DayReport, SignedOutVisitor.SignIn })
            {
                var filter = new FlightListAccessAttribute { SignedOut = signedOut };
                Assert.IsNull(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.ActivePilot), club: "ØSF"));
                Assert.IsNull(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.NoPilot, "Administrator"), club: "ØSF"));
            }
        }

        [TestMethod]
        public void Changing_a_flight_needs_an_active_pilot_or_an_administrator()
        {
            var filter = new FlightListAccessAttribute { ToChange = true, SignedOut = SignedOutVisitor.SignIn };

            Assert.IsInstanceOfType(Run(filter, SignedOut, club: "ØSF"), typeof(HttpUnauthorizedResult));
            foreach (var role in new[] { null, "Manager", "Editor" })
                AssertPilotNotFound(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.NoPilot, role), club: "ØSF"));
            Assert.IsNull(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.ActivePilot), club: "ØSF"));
            Assert.IsNull(Run(filter, MemberAccessTest.Request(true, MemberAccessTest.NoPilot, "Administrator"), club: "ØSF"));
        }

        [TestMethod]
        [TestCategory("Integration")] // the club part of the address is checked against the clubs in the database
        public void Day_report_redirect_gives_the_expected_address()
        {
            var folder = Directory.GetDirectoryRoot(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\..\\..\\FlightJournal.Web\\App_Data"));
            AppDomain.CurrentDomain.SetData("DataDirectory", folder);

            Assert.AreEqual("/%C3%98SF", RedirectAddress("~/ØSF/Flight/Grid", null));
            Assert.AreEqual("/%C3%98SF/2014-06-21", RedirectAddress("~/ØSF/Flight/Grid", "2014-06-21"));
            Assert.AreEqual("/AASVK", RedirectAddress("~/AASVK/Flight", null));
            Assert.AreEqual("/", RedirectAddress("~/Flight", null));
            Assert.AreEqual("/2014-06-21", RedirectAddress("~/Flight/Date", "2014-06-21"));
        }

        private static string RedirectAddress(string path, string date)
        {
            var routes = new RouteCollection();
            RouteConfig.RegisterRoutes(routes, true);
            var context = SignedOut;
            A.CallTo(() => context.Request.AppRelativeCurrentExecutionFilePath).Returns(path);
            A.CallTo(() => context.Request.ApplicationPath).Returns("/");
            A.CallTo(() => context.Response.ApplyAppPathModifier(A<string>._)).ReturnsLazily((string address) => address);
            A.CallTo(() => context.GetService(A<Type>._)).Returns(null);
            var routeData = routes.GetRouteData(context);
            Assert.IsNotNull(routeData, path);

            var redirect = Run(new FlightListAccessAttribute(), context, routeData, date) as RedirectToRouteResult;
            Assert.IsNotNull(redirect, path);
            return UrlHelper.GenerateUrl(redirect.RouteName, null, null, redirect.RouteValues, routes, new RequestContext(context, routeData), false);
        }

        private static MethodInfo[] FlightActions()
        {
            return typeof(FlightController)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => typeof(ActionResult).IsAssignableFrom(m.ReturnType) && !m.IsDefined(typeof(NonActionAttribute), true))
                .ToArray();
        }

        [TestMethod]
        public void Flight_lists_details_and_change_logs_use_the_filter()
        {
            var expected = new[]
            {
                new { Action = "Index", SignedOut = SignedOutVisitor.DayReport },
                new { Action = "Grid", SignedOut = SignedOutVisitor.DayReport },
                new { Action = "Date", SignedOut = SignedOutVisitor.DayReport },
                new { Action = "History", SignedOut = SignedOutVisitor.SignIn },
                // Visitors come from the day report, so sending them back there would look as if nothing happened
                new { Action = "Details", SignedOut = SignedOutVisitor.SignIn },
                new { Action = "ChangeHistory", SignedOut = SignedOutVisitor.SignIn }
            };

            foreach (var e in expected)
            {
                var filter = FlightActions().Single(m => m.Name == e.Action).GetCustomAttribute<FlightListAccessAttribute>();
                Assert.IsNotNull(filter, e.Action);
                Assert.AreEqual(e.SignedOut, filter.SignedOut, e.Action);
                Assert.IsFalse(filter.ToChange, e.Action);
            }
        }

        [TestMethod]
        public void Every_other_flight_action_follows_the_rule_for_changes()
        {
            var reading = new[] { "Index", "Grid", "Date", "History", "Details", "ChangeHistory" };

            // By method, not by name, so both halves of a form are covered, and a new action without the rule fails
            var missing = FlightActions()
                .Where(m => !reading.Contains(m.Name))
                .Where(m =>
                {
                    var filter = m.GetCustomAttribute<FlightListAccessAttribute>();
                    return filter == null || !filter.ToChange || filter.SignedOut != SignedOutVisitor.SignIn;
                })
                .Select(m => m.ToString())
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            Assert.AreEqual("", string.Join(", ", missing));
        }

        [TestMethod]
        public void Live_updates_require_sign_in()
        {
            // By name, so the tests don't need a reference to SignalR
            var hub = typeof(FlightController).Assembly.GetType("FlightJournal.Web.Hubs.FlightsHub", true);

            CollectionAssert.Contains(hub.GetCustomAttributesData().Select(a => a.AttributeType.FullName).ToList(),
                "Microsoft.AspNet.SignalR.AuthorizeAttribute");
        }
    }
}
