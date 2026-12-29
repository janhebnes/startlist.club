using System;
using FlightJournal.Web.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Integration
{
    /// <summary>The change log names the person who departed, landed, commented on or permanently deleted a flight.</summary>
    [TestClass]
    public class FlightTimesChangedByTest : FlightActionTest
    {
        [TestMethod]
        [TestCategory("Integration")]
        public void Departing_stores_the_name()
        {
            var id = AddFlight(DateTime.Today, f => f.Departure = f.Landing = null).FlightId;

            As<FlightController>(SignIn(Data.HomePilot2)).Depart(id, null);

            Assert.IsNotNull(Stored(id).Departure);
            Assert.AreEqual(Data.HomePilot2.ToString(), Stored(id).LastUpdatedBy);
            Assert.AreEqual(Data.HomePilot2.ToString(), LastLogged(id).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Landing_stores_the_name()
        {
            var id = AddFlight(DateTime.Today, f => f.Landing = null).FlightId;

            As<FlightController>(SignIn(Data.HomePilot2)).Land(id, null);

            Assert.IsNotNull(Stored(id).Landing);
            Assert.AreEqual(Data.HomePilot2.ToString(), Stored(id).LastUpdatedBy);
            Assert.AreEqual(Data.HomePilot2.ToString(), LastLogged(id).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Commenting_stores_the_name()
        {
            var id = AddFlight(DateTime.Today).FlightId;

            As<FlightController>(SignIn(Data.HomePilot2)).SetComment(id, "Changed");

            Assert.AreEqual("Changed", Stored(id).Description);
            Assert.AreEqual(Data.HomePilot2.ToString(), Stored(id).LastUpdatedBy);
            Assert.AreEqual(Data.HomePilot2.ToString(), LastLogged(id).LastUpdatedBy);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Deleting_permanently_logs_the_name()
        {
            var id = AddFlight(DateTime.Today).FlightId;
            var former = FormerPilot();

            As<FlightController>(SignIn(former, "Administrator")).DeleteConfirmed(id);

            Assert.IsNull(Stored(id));
            Assert.AreEqual("Deleted", LastLogged(id).State);
            Assert.AreEqual(former.ToString(), LastLogged(id).LastUpdatedBy);
        }
    }
}
