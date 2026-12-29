using System;
using FlightJournal.Web.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class PilotChoicePolicyTest
    {
        private static readonly DateTime Now = new DateTime(2026, 6, 1, 12, 0, 0);
        private static readonly ApplicationUser User = new ApplicationUser { UserName = "a@example.invalid", Email = "a@example.invalid" };

        [TestMethod]
        public void Active_pilot_can_be_chosen_without_matching_contact_details()
        {
            Assert.AreEqual(PilotChoice.Allowed, PilotChoicePolicy.For(User, new Pilot { Email = "b@example.invalid" }, Now));
            Assert.AreEqual(PilotChoice.Allowed, PilotChoicePolicy.For(User, new Pilot { ExitDate = Now.AddDays(1) }, Now));
            Assert.AreEqual("", PilotChoicePolicy.Text(PilotChoice.Allowed));
        }

        [TestMethod]
        public void Former_member_can_not_be_chosen()
        {
            Assert.AreEqual(PilotChoice.MembershipEnded, PilotChoicePolicy.For(User, new Pilot { ExitDate = Now.AddDays(-1) }, Now));
            Assert.AreEqual(PilotChoicePolicy.NotActiveText, PilotChoicePolicy.Text(PilotChoice.MembershipEnded));
        }

        [TestMethod]
        public void Unknown_pilot_can_not_be_chosen()
        {
            Assert.AreEqual(PilotChoice.NotFound, PilotChoicePolicy.For(User, null, Now));
            Assert.AreEqual(PilotChoicePolicy.NotActiveText, PilotChoicePolicy.Text(PilotChoice.NotFound));
        }

        [TestMethod]
        public void No_pilot_can_be_chosen_for_an_sms_account()
        {
            var user = new ApplicationUser { UserName = "+4500123456", Email = "4500123456@sms.invalid", EmailConfirmed = true };

            Assert.AreEqual(PilotChoice.SignsInBySms, PilotChoicePolicy.For(user, new Pilot(), Now));
            Assert.AreNotEqual("", PilotChoicePolicy.Text(PilotChoice.SignsInBySms));
        }
    }
}
