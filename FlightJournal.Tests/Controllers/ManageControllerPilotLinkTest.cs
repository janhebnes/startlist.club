using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FakeItEasy;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Controllers
{
    /// <summary>
    /// Choosing a pilot profile for an account. Runs against the two LocalDB development databases. The controller opens
    /// its own connections to both, so the tests save tagged synthetic rows and delete them again in TestCleanup.
    /// </summary>
    [TestClass]
    public class ManageControllerPilotLinkTest
    {
        private static readonly DateTime Created = new DateTime(2000, 1, 1);

        private readonly List<int> _pilotIds = new List<int>();
        private string _tag;
        private string _userId;
        private int _clubId;
        private int _locationId;

        private string OwnEmail => $"own.{_tag}@example.invalid";
        private string OtherEmail => $"other.{_tag}@example.invalid";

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
            }
        }

        [TestCleanup]
        public void TestCleanup()
        {
            using (var db = new ApplicationDbContext())
            {
                foreach (var user in db.Users.Where(u => u.Id == _userId).ToList())
                    db.Users.Remove(user);
                db.SaveChanges();
            }
            using (var db = new FlightContext())
            {
                db.Pilots.RemoveRange(db.Pilots.Where(p => _pilotIds.Contains(p.PilotId)));
                db.SaveChanges();
                db.Clubs.RemoveRange(db.Clubs.Where(c => c.ClubId == _clubId));
                db.SaveChanges();
                db.Locations.RemoveRange(db.Locations.Where(l => l.LocationId == _locationId));
                db.SaveChanges();
            }
        }

        private int AddPilot(string email, string phone = null, string instructorId = null, DateTime? exitDate = null)
        {
            using (var db = new FlightContext())
            {
                var pilot = db.Pilots.Add(new Pilot
                {
                    Name = "Test pilot " + _tag, ClubId = _clubId,
                    Email = email, MobilNumber = phone, InstructorId = instructorId, ExitDate = exitDate
                });
                db.SaveChanges();
                _pilotIds.Add(pilot.PilotId);
                return pilot.PilotId;
            }
        }

        private void AddUser(int? boundTo = null, string phone = null)
        {
            using (var db = new ApplicationDbContext())
            {
                var user = new ApplicationUser
                {
                    UserName = OwnEmail, Email = OwnEmail, EmailConfirmed = true,
                    PhoneNumber = phone, PhoneNumberConfirmed = phone != null,
                    BoundToPilotId = boundTo?.ToString(CultureInfo.InvariantCulture),
                    SecurityStamp = Guid.NewGuid().ToString()
                };
                db.Users.Add(user);
                db.SaveChanges();
                _userId = user.Id;
            }
        }

        private int? StoredLink()
        {
            using (var db = new ApplicationDbContext())
            {
                var link = db.Users.Single(u => u.Id == _userId).BoundToPilotId;
                return link == null ? (int?)null : int.Parse(link, CultureInfo.InvariantCulture);
            }
        }

        private T WithController<T>(Func<ManageController, T> action)
        {
            using (var db = new ApplicationDbContext())
            using (var controller = new ManageController(new ApplicationUserManager(new UserStore<ApplicationUser>(db))))
            {
                var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, _userId) }, "Test");
                var httpContext = A.Fake<HttpContextBase>();
                A.CallTo(() => httpContext.User).Returns(new ClaimsPrincipal(identity));
                controller.ControllerContext = new ControllerContext(httpContext, new RouteData(), controller);
                return action(controller);
            }
        }

        private object LinkPilot(string pilot)
        {
            var result = WithController(c => c.LinkPilot(pilot).GetAwaiter().GetResult()) as RedirectToRouteResult;
            Assert.IsNotNull(result);
            Assert.AreEqual("ManagePilotBinding", result.RouteValues["action"]);
            return result.RouteValues["Message"];
        }

        private object LinkPilot(int pilotId)
        {
            return LinkPilot(pilotId.ToString(CultureInfo.InvariantCulture));
        }

        private ManagePilotBindingViewModel OpenPage()
        {
            return (ManagePilotBindingViewModel)WithController(c => c.ManagePilotBinding(null)).Model;
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_with_shared_email_is_linked()
        {
            var own = AddPilot(OwnEmail);
            AddUser();

            Assert.AreEqual(ManageController.ManageMessageId.BindToPilotSuccess, LinkPilot(own));
            Assert.AreEqual(own, StoredLink());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Account_with_two_matching_pilots_can_switch()
        {
            var first = AddPilot(OwnEmail);
            var second = AddPilot(OwnEmail);
            AddUser(boundTo: first);

            Assert.AreEqual(ManageController.ManageMessageId.BindToPilotSuccess, LinkPilot(second));
            Assert.AreEqual(second, StoredLink());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_without_shared_contact_is_not_linked()
        {
            var own = AddPilot(OwnEmail);
            var other = AddPilot(OtherEmail, "+4500000102", instructorId: "T1");
            AddUser(boundTo: own, phone: "+4500000101");

            var message = LinkPilot(other);

            Assert.AreEqual(own, StoredLink());
            Assert.AreEqual(ManageController.ManageMessageId.Error, message);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Expired_pilot_is_not_linked()
        {
            var own = AddPilot(OwnEmail);
            var expired = AddPilot(OwnEmail, exitDate: DateTime.Now.AddDays(-2));
            AddUser(boundTo: own);

            var message = LinkPilot(expired);

            Assert.AreEqual(own, StoredLink());
            Assert.AreEqual(ManageController.ManageMessageId.Error, message);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Unreadable_or_unknown_pilot_id_gives_the_normal_error_message()
        {
            var own = AddPilot(OwnEmail);
            AddUser(boundTo: own);

            foreach (var id in new[] { "abc", "", null, "99999999999", "-1" })
            {
                Assert.AreEqual(ManageController.ManageMessageId.Error, LinkPilot(id), $"'{id}'");
                Assert.AreEqual(own, StoredLink(), $"'{id}'");
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Page_lists_only_matching_pilots()
        {
            // The phone number is unique per run, so rows from other sources can't match it
            var digits = (Math.Abs(_tag.GetHashCode()) % 1000000).ToString("000000", CultureInfo.InvariantCulture);
            var phone = "+45000" + digits + "9";
            var byEmail = AddPilot(OwnEmail);
            var byEmailWithSpaceAndCase = AddPilot(" " + OwnEmail.ToUpperInvariant());
            var byPhoneWithSpaces = AddPilot(OtherEmail, "+45 000 " + digits + " 9");
            var byPhoneWithZeros = AddPilot(null, "0045000" + digits + "9");
            AddPilot(OtherEmail, "+4500000102");
            AddPilot(null);
            AddPilot(OwnEmail, exitDate: DateTime.Now.AddDays(-2));
            AddUser(phone: phone);

            var model = OpenPage();

            Assert.IsNull(model.CurrentPilotBinding);
            CollectionAssert.AreEquivalent(new[] { byEmail, byEmailWithSpaceAndCase, byPhoneWithSpaces, byPhoneWithZeros },
                model.PotentialPilotBindings.Select(p => p.PilotId).ToList());
            Assert.IsTrue(model.PotentialPilotBindings.All(p => p.Club.ClubId == _clubId), "The page shows the club name");
            Assert.IsNull(StoredLink());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Page_does_not_list_the_current_pilot()
        {
            var current = AddPilot(OwnEmail);
            var second = AddPilot(OwnEmail);
            AddUser(boundTo: current);

            var model = OpenPage();

            Assert.AreEqual(current, model.CurrentPilotBinding.PilotId);
            Assert.AreEqual(second, model.PotentialPilotBindings.Single().PilotId);
            Assert.AreEqual(current, StoredLink());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Single_match_is_linked_automatically()
        {
            var own = AddPilot(OwnEmail);
            AddPilot(OtherEmail);
            AddUser();

            var model = OpenPage();

            Assert.AreEqual(own, model.CurrentPilotBinding.PilotId);
            Assert.AreEqual(0, model.PotentialPilotBindings.Count);
            Assert.AreEqual(own, StoredLink());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Two_matches_are_not_linked_automatically()
        {
            AddPilot(OwnEmail);
            AddPilot(OwnEmail);
            AddUser();

            Assert.AreEqual(2, OpenPage().PotentialPilotBindings.Count);
            Assert.IsNull(StoredLink());
        }
    }
}
