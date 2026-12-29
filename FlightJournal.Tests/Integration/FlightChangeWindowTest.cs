using System;
using FlightJournal.Web.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Integration
{
    /// <summary>Departing, landing, hiding and restoring a flight follow the same date rule as editing it.</summary>
    [TestClass]
    public class FlightChangeWindowTest : FlightActionTest
    {
        private static readonly DateTime Yesterday = DateTime.Today.AddDays(-1);
        private static readonly DateTime Old = DateTime.Today.AddDays(-10);

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_lands_a_flight_still_open_from_the_day_before()
        {
            var id = AddFlight(Yesterday, f => f.Landing = null).FlightId;

            As<FlightController>(SignIn(Data.HomePilot2)).Land(id, null);

            Assert.AreEqual(Yesterday, Stored(id).Landing?.Date, "The landing belongs to the flight's own date");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_departs_hides_and_restores_a_flight_from_the_day_before()
        {
            var depart = AddFlight(Yesterday, f => f.Departure = f.Landing = null).FlightId;
            var hide = AddFlight(Yesterday).FlightId;
            var restore = AddFlight(Yesterday, f => f.Deleted = Yesterday).FlightId;
            var controller = As<FlightController>(SignIn(Data.HomePilot2));

            controller.Depart(depart, null);
            controller.DisableConfirmed(hide);
            controller.Enable(restore);

            Assert.IsNotNull(Stored(depart).Departure);
            Assert.IsNotNull(Stored(hide).Deleted);
            Assert.IsNull(Stored(restore).Deleted);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_does_not_change_an_old_flight()
        {
            var open = AddFlight(Old, f => f.Departure = f.Landing = null).FlightId;
            var hide = AddFlight(Old).FlightId;
            var restore = AddFlight(Old, f => f.Deleted = Old).FlightId;
            var controller = As<FlightController>(SignIn(Data.HomePilot2));

            AssertRestricted(controller.Depart(open, null));
            AssertRestricted(controller.Land(open, null));
            AssertRestricted(controller.Disable(hide));
            AssertRestricted(controller.DisableConfirmed(hide));
            AssertRestricted(controller.Enable(restore));

            Assert.IsNull(Stored(open).Departure);
            Assert.IsNull(Stored(open).Landing);
            Assert.IsNull(Stored(hide).Deleted);
            Assert.IsNotNull(Stored(restore).Deleted);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Administrator_changes_an_old_flight()
        {
            var open = AddFlight(Old, f => f.Landing = null).FlightId;
            var hide = AddFlight(Old).FlightId;
            var restore = AddFlight(Old, f => f.Deleted = Old).FlightId;
            var controller = As<FlightController>(SignIn(FormerPilot(), "Administrator"));

            controller.Land(open, null);
            controller.DisableConfirmed(hide);
            controller.Enable(restore);

            Assert.IsNotNull(Stored(open).Landing);
            Assert.IsNotNull(Stored(hide).Deleted);
            Assert.IsNull(Stored(restore).Deleted);
        }
    }
}
