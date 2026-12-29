using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Web;
using FakeItEasy;
using FlightJournal.Web.Extensions;
using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class MemberAccessTest
    {
        /// <summary>A request as the app sees it. The linked pilot is kept in Items during a request; no pilot is an empty one.</summary>
        internal static HttpContextBase Request(bool signedIn, Pilot pilot = null, string role = null, string userId = "test")
        {
            var claims = new List<Claim> { new Claim(ClaimTypes.NameIdentifier, userId) };
            if (role != null)
                claims.Add(new Claim(ClaimTypes.Role, role));
            var identity = signedIn ? new ClaimsIdentity(claims, "Test") : new ClaimsIdentity();

            var context = A.Fake<HttpContextBase>();
            var items = new Hashtable();
            if (pilot != null)
                items["CurrentUserPilot"] = pilot;
            A.CallTo(() => context.Items).Returns(items);
            A.CallTo(() => context.User).Returns(new ClaimsPrincipal(identity));
            A.CallTo(() => context.Request.IsAuthenticated).Returns(signedIn);
            return context;
        }

        internal static Pilot NoPilot => new Pilot();
        internal static Pilot ActivePilot => new Pilot { PilotId = 7, ClubId = 3, Name = "Test Pilot" };

        [TestMethod]
        public void Signed_out_visitor_has_no_access()
        {
            var request = Request(signedIn: false);

            Assert.IsFalse(MemberAccess.IsActivePilot(request));
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(request));
        }

        [TestMethod]
        public void Signed_out_visitor_has_no_access_even_with_a_pilot_on_the_request()
        {
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(Request(signedIn: false, pilot: ActivePilot)));
        }

        [TestMethod]
        public void Missing_request_or_user_has_no_access()
        {
            var noUser = A.Fake<HttpContextBase>();
            A.CallTo(() => noUser.User).Returns(null);

            Assert.IsFalse(MemberAccess.CanSeeFlightLists(null));
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(noUser));
        }

        [TestMethod]
        public void Active_pilot_has_access()
        {
            var request = Request(signedIn: true, pilot: ActivePilot);

            Assert.IsTrue(MemberAccess.IsActivePilot(request));
            Assert.IsTrue(MemberAccess.CanSeeFlightLists(request));
        }

        [TestMethod]
        public void Active_pilot_has_access_also_when_another_club_is_chosen()
        {
            var request = Request(signedIn: true, pilot: ActivePilot);
            request.Items["CurrentClub"] = new Club { ClubId = 99, ShortName = "OTHER" };

            Assert.IsTrue(MemberAccess.CanSeeFlightLists(request));
        }

        [TestMethod]
        public void Signed_in_without_a_pilot_has_no_access()
        {
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(Request(signedIn: true, pilot: NoPilot)));
        }

        [TestMethod]
        public void Administrator_without_a_pilot_has_access()
        {
            var request = Request(signedIn: true, pilot: NoPilot, role: "Administrator");

            Assert.IsFalse(MemberAccess.IsActivePilot(request));
            Assert.IsTrue(MemberAccess.CanSeeFlightLists(request));
        }

        [TestMethod]
        public void Manager_and_editor_without_a_pilot_have_no_access()
        {
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(Request(signedIn: true, pilot: NoPilot, role: "Manager")));
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(Request(signedIn: true, pilot: NoPilot, role: "Editor")));
        }

        [TestMethod]
        public void Nobody_changes_flights_without_an_active_pilot()
        {
            var noUser = A.Fake<HttpContextBase>();
            A.CallTo(() => noUser.User).Returns(null);

            Assert.IsFalse(MemberAccess.CanChangeFlights(null));
            Assert.IsFalse(MemberAccess.CanChangeFlights(noUser));
            Assert.IsFalse(MemberAccess.CanChangeFlights(Request(signedIn: false)));
            Assert.IsFalse(MemberAccess.CanChangeFlights(Request(signedIn: false, pilot: ActivePilot)));
            Assert.IsFalse(MemberAccess.CanChangeFlights(Request(signedIn: true, pilot: NoPilot)));
            Assert.IsFalse(MemberAccess.CanChangeFlights(Request(signedIn: true, pilot: NoPilot, role: "Manager")));
            Assert.IsFalse(MemberAccess.CanChangeFlights(Request(signedIn: true, pilot: NoPilot, role: "Editor")));
        }

        [TestMethod]
        public void Active_pilot_changes_flights_with_and_without_a_role()
        {
            foreach (var role in new[] { null, "Editor", "Manager", "Administrator" })
                Assert.IsTrue(MemberAccess.CanChangeFlights(Request(signedIn: true, pilot: ActivePilot, role: role)), role ?? "no role");
        }

        [TestMethod]
        public void Administrator_without_a_pilot_changes_flights_of_any_date()
        {
            var request = Request(signedIn: true, pilot: NoPilot, role: "Administrator");

            Assert.IsTrue(MemberAccess.CanChangeFlights(request));
            Assert.IsTrue(request.User.IsEditor());
            Assert.IsTrue(FlightEditPolicy.CanEdit(new DateTime(2014, 6, 21), request.User.IsEditor(), new DateTime(2026, 12, 29)));
        }
    }

    /// <summary>
    /// The exit date is checked when the pilot is read, so these run against the two LocalDB development databases, with
    /// tagged synthetic rows that TestCleanup deletes again.
    /// </summary>
    [TestClass]
    public class MemberAccessExitDateTest
    {
        private static readonly DateTime Created = new DateTime(2000, 1, 1);

        private string _tag;
        private string _userId;
        private int _pilotId;
        private int _clubId;
        private int _locationId;
        private ApplicationDbContext _userDb;

        [ClassInitialize]
        public static void ClassInitialize(TestContext context)
        {
            // Same databases as the other integration tests
            var folder = Directory.GetDirectoryRoot(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\..\\..\\FlightJournal.Web\\App_Data"));
            AppDomain.CurrentDomain.SetData("DataDirectory", folder);
            using (var db = new FlightContext())
                db.Database.Initialize(false);
            using (var db = new ApplicationDbContext())
                db.Database.Initialize(false);
        }

        [TestInitialize]
        public void TestInitialize()
        {
            _tag = Guid.NewGuid().ToString("N").Substring(0, 12);
            _userDb = new ApplicationDbContext();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            foreach (var user in _userDb.Users.Where(u => u.Id == _userId).ToList())
                _userDb.Users.Remove(user);
            _userDb.SaveChanges();
            _userDb.Dispose();
            using (var db = new FlightContext())
            {
                db.Pilots.RemoveRange(db.Pilots.Where(p => p.PilotId == _pilotId));
                db.SaveChanges();
                db.Clubs.RemoveRange(db.Clubs.Where(c => c.ClubId == _clubId));
                db.SaveChanges();
                db.Locations.RemoveRange(db.Locations.Where(l => l.LocationId == _locationId));
                db.SaveChanges();
            }
        }

        /// <summary>A signed-in request whose pilot is read from the database, as in the running app.</summary>
        private HttpContextBase RequestFor(DateTime? exitDate, string role = null)
        {
            using (var db = new FlightContext())
            {
                var location = db.Locations.Add(new Location
                {
                    Name = "Test " + _tag, ICAO = "XXXX",
                    CreatedTimestamp = Created, LastUpdatedTimestamp = Created, CreatedBy = "test", LastUpdatedBy = "test"
                });
                db.SaveChanges();
                _locationId = location.LocationId;
                var club = db.Clubs.Add(new Club { ShortName = "T" + _tag, Name = "Test club " + _tag, LocationId = _locationId });
                db.SaveChanges();
                _clubId = club.ClubId;
                var pilot = db.Pilots.Add(new Pilot { Name = "Test pilot " + _tag, ClubId = _clubId, ExitDate = exitDate });
                db.SaveChanges();
                _pilotId = pilot.PilotId;
            }

            var email = $"member.{_tag}@example.invalid";
            var user = _userDb.Users.Add(new ApplicationUser
            {
                UserName = email, Email = email, EmailConfirmed = true,
                BoundToPilotId = _pilotId.ToString(CultureInfo.InvariantCulture), SecurityStamp = Guid.NewGuid().ToString()
            });
            _userDb.SaveChanges();
            _userId = user.Id;

            var request = MemberAccessTest.Request(signedIn: true, role: role, userId: _userId);
            // Where the app keeps the user manager during a request
            request.Items["owin.Environment"] = new Dictionary<string, object>
            {
                ["AspNet.Identity.Owin:" + typeof(ApplicationUserManager).AssemblyQualifiedName] =
                    new ApplicationUserManager(new UserStore<ApplicationUser>(_userDb))
            };
            return request;
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_without_an_exit_date_has_access()
        {
            var request = RequestFor(exitDate: null);

            Assert.IsTrue(MemberAccess.CanSeeFlightLists(request));
            Assert.IsTrue(MemberAccess.CanChangeFlights(request));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_with_a_future_exit_date_has_access()
        {
            var request = RequestFor(DateTime.Now.AddDays(10));

            Assert.IsTrue(MemberAccess.CanSeeFlightLists(request));
            Assert.IsTrue(MemberAccess.CanChangeFlights(request));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Active_pilot_changes_flights_also_when_another_club_is_chosen()
        {
            var request = RequestFor(exitDate: null);
            request.Items["CurrentClub"] = new Club { ClubId = -1, ShortName = "OTHER" };

            Assert.IsTrue(MemberAccess.CanChangeFlights(request));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Manager_whose_exit_date_has_passed_does_not_change_flights()
        {
            Assert.IsFalse(MemberAccess.CanChangeFlights(RequestFor(DateTime.Now.AddDays(-10), role: "Manager")));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Editor_whose_exit_date_has_passed_does_not_change_flights()
        {
            Assert.IsFalse(MemberAccess.CanChangeFlights(RequestFor(DateTime.Now.AddDays(-10), role: "Editor")));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_whose_exit_date_has_passed_has_no_access()
        {
            var request = RequestFor(DateTime.Now.AddDays(-10));

            Assert.IsNull(_userDb.Users.Find(_userId).Pilot);
            Assert.IsFalse(MemberAccess.IsActivePilot(request));
            Assert.IsFalse(MemberAccess.CanSeeFlightLists(request));
            Assert.IsFalse(MemberAccess.CanChangeFlights(request));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Administrator_linked_to_a_pilot_whose_exit_date_has_passed_has_access()
        {
            var request = RequestFor(DateTime.Now.AddDays(-10), role: "Administrator");

            Assert.IsFalse(MemberAccess.IsActivePilot(request));
            Assert.IsTrue(MemberAccess.CanSeeFlightLists(request));
            Assert.IsTrue(MemberAccess.CanChangeFlights(request));
        }
    }
}
