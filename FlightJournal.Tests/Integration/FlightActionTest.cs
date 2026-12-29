using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using System.Transactions;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FakeItEasy;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Models;
using FlightJournal.Web.Models.Report;
using Microsoft.AspNet.Identity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SyntheticReportData = FlightJournal.Tests.Integration.ReportLoadTest.SyntheticReportData;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// Runs controller actions as a made-up visitor against the LocalDB development database. Everything happens inside a
    /// TransactionScope that is never completed, so all synthetic data is rolled back. The account itself is never stored.
    /// </summary>
    public abstract class FlightActionTest
    {
        internal const string UserId = "0a1b2c3d-0000-0000-0000-000000000000";

        private TransactionScope _scope;
        internal FlightContext Db;
        internal SyntheticReportData Data;

        [TestInitialize]
        public void TestInitialize()
        {
            // Same database as the other integration tests; migrations and seeding run outside the test transaction
            var folder = Directory.GetDirectoryRoot(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\..\\..\\FlightJournal.Web\\App_Data"));
            AppDomain.CurrentDomain.SetData("DataDirectory", folder);
            using (var db = new FlightContext())
                db.Database.Initialize(false);

            AvailableDatesCache.ResetForTests();
            _scope = new TransactionScope(TransactionScopeOption.RequiresNew,
                new TransactionOptions { IsolationLevel = IsolationLevel.ReadCommitted, Timeout = TimeSpan.FromMinutes(5) });
            Db = new FlightContext();
            Data = SyntheticReportData.Create(Db);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            HttpContext.Current = null;
            Db.Dispose();
            _scope.Dispose(); // never completed: rolls back
            AvailableDatesCache.ResetForTests();
        }

        /// <summary>A pilot in the database whose membership has ended.</summary>
        internal Pilot FormerPilot()
        {
            Data.AwayPilot.ExitDate = DateTime.Now.AddDays(-10);
            Db.SaveChanges();
            return Data.AwayPilot;
        }

        /// <summary>Makes the visitor the current one, linked to the pilot with this id. The pilot is read as in the running app.</summary>
        internal static HttpContextBase SignIn(string boundToPilotId, string role = null)
        {
            var claims = new List<Claim> { new Claim(ClaimTypes.NameIdentifier, UserId), new Claim(ClaimTypes.Name, "made.up@example.invalid") };
            if (role != null)
                claims.Add(new Claim(ClaimTypes.Role, role));

            var store = A.Fake<IUserStore<ApplicationUser>>();
            A.CallTo(() => store.FindByIdAsync(UserId)).Returns(Task.FromResult(new ApplicationUser
            {
                Id = UserId, UserName = "made.up@example.invalid", Email = "made.up@example.invalid", BoundToPilotId = boundToPilotId
            }));

            HttpContext.Current = new HttpContext(new HttpRequest("", "http://localhost/", ""), new HttpResponse(new StringWriter()))
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
            };
            var context = new HttpContextWrapper(HttpContext.Current);
            // Where the app keeps the user manager during a request
            context.Items["owin.Environment"] = new Dictionary<string, object>
            {
                ["AspNet.Identity.Owin:" + typeof(ApplicationUserManager).AssemblyQualifiedName] = new ApplicationUserManager(store)
            };
            return context;
        }

        internal static HttpContextBase SignIn(Pilot pilot, string role = null)
        {
            return SignIn(pilot.PilotId.ToString(), role);
        }

        internal static T As<T>(HttpContextBase context) where T : Controller, new()
        {
            var controller = new T();
            controller.ControllerContext = new ControllerContext(context, new RouteData(), controller);
            return controller;
        }

        /// <summary>A saved flight, last changed by "test".</summary>
        internal Flight AddFlight(DateTime date, Action<Flight> change = null)
        {
            var flight = Data.AddFlight(Db, date, Data.Home, Data.HomePilot, null, Data.HomePilot);
            change?.Invoke(flight);
            Db.SaveChanges();
            // The change log is keyed on the time, about 3 ms resolution, so the action's own row must come later
            System.Threading.Thread.Sleep(20);
            return flight;
        }

        /// <summary>The flight as stored now, or null when it is gone.</summary>
        internal Flight Stored(Guid id)
        {
            return Db.Flights.AsNoTracking().SingleOrDefault(f => f.FlightId == id);
        }

        internal FlightVersionHistory LastLogged(Guid id)
        {
            return Db.FlightVersions.AsNoTracking().Where(f => f.FlightId == id).OrderByDescending(f => f.Created).First();
        }

        internal static void AssertRestricted(ActionResult result)
        {
            var redirect = result as RedirectToRouteResult;
            Assert.IsNotNull(redirect, "Expected a redirect, got " + (result?.GetType().Name ?? "nothing"));
            Assert.AreEqual("Error", redirect.RouteValues["controller"]);
            Assert.AreEqual("Restricted", redirect.RouteValues["action"]);
        }
    }
}
