using System;
using System.Linq;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Integration
{
    /// <summary>The name shown in the change log for each kind of visitor, and that the actions store it.</summary>
    [TestClass]
    public class FlightChangedByTest : FlightActionTest
    {
        [TestMethod]
        [TestCategory("Integration")]
        public void Active_pilot_is_named_as_before()
        {
            Assert.AreEqual(Data.HomePilot2.ToString(), MemberAccess.ChangedBy(SignIn(Data.HomePilot2)));
            Assert.AreEqual(Data.HomePilot2.ToString(), MemberAccess.ChangedBy(SignIn(Data.HomePilot2, "Administrator")));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Administrator_whose_pilot_has_left_is_named_as_that_pilot()
        {
            var former = FormerPilot();
            StringAssert.Contains(former.ToString(), Data.AwayClub.ShortName, "The text includes the club");

            Assert.AreEqual(former.ToString(), MemberAccess.ChangedBy(SignIn(former, "Administrator")));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Administrator_without_a_pilot_is_named_by_role_and_short_account_id()
        {
            foreach (var link in new[] { null, int.MaxValue.ToString() })
                Assert.AreEqual("Administrator 0a1b2c3d", MemberAccess.ChangedBy(SignIn(link, "Administrator")), "Link: " + (link ?? "none"));
        }

        /// <summary>An administrator whose pilot has left, because an active pilot was named before too.</summary>
        private T Administrator<T>(out string name) where T : System.Web.Mvc.Controller, new()
        {
            var former = FormerPilot();
            name = former.ToString();
            return As<T>(SignIn(former, "Administrator"));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Create_stores_the_name()
        {
            var controller = Administrator<FlightController>(out var name);

            controller.Create(new Flight
            {
                Date = DateTime.Today, PlaneId = Data.Plane.PlaneId, PilotId = Data.HomePilot.PilotId, BetalerId = Data.HomePilot.PilotId,
                StartTypeId = Data.StartType.StartTypeId, StartedFromId = Data.Home.LocationId, Description = Data.Home.Name
            });

            Assert.AreEqual(name, Db.Flights.AsNoTracking().Single(f => f.Description == Data.Home.Name).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Duplicate_stores_the_name()
        {
            var original = AddFlight(DateTime.Today);

            Administrator<FlightController>(out var name).Duplicate(original.FlightId);

            var copy = Db.Flights.AsNoTracking().Single(f => f.PlaneId == Data.Plane.PlaneId && f.FlightId != original.FlightId);
            Assert.AreEqual(name, copy.LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Edit_stores_the_name()
        {
            var id = AddFlight(DateTime.Today).FlightId;
            var posted = Stored(id);
            posted.Description = "Changed";

            Administrator<FlightController>(out var name).Edit(posted);

            Assert.AreEqual("Changed", Stored(id).Description);
            Assert.AreEqual(name, Stored(id).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Hiding_and_restoring_stores_the_name()
        {
            var hide = AddFlight(DateTime.Today).FlightId;
            var restore = AddFlight(DateTime.Today, f => f.Deleted = DateTime.Now).FlightId;
            var controller = Administrator<FlightController>(out var name);

            controller.DisableConfirmed(hide);
            controller.Enable(restore);

            Assert.IsNotNull(Stored(hide).Deleted);
            Assert.AreEqual(name, Stored(hide).LastUpdatedBy);
            Assert.IsNull(Stored(restore).Deleted);
            Assert.AreEqual(name, Stored(restore).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Training_data_stores_the_name_on_the_flight()
        {
            var id = AddFlight(DateTime.Today).FlightId;

            Administrator<TrainingLogController>(out var name).UpdateTrainingFlight(new FlightData { flightId = id.ToString() });

            Assert.AreEqual(name, Stored(id).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_union_id_stores_the_name_on_the_pilots_training_flights()
        {
            var id = AddFlight(DateTime.Today, f => f.HasTrainingData = true).FlightId;
            var pilot = Data.HomePilot;

            Administrator<PilotController>(out var name).Edit(new PilotDetailsViewModel
            {
                PilotId = pilot.PilotId, ClubId = pilot.ClubId, Name = pilot.Name, MemberId = pilot.MemberId, UnionId = pilot.UnionId + "X"
            });

            Assert.AreEqual(name, Stored(id).LastUpdatedBy);
        }
    }
}
