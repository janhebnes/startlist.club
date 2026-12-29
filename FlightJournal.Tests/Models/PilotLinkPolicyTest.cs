using System;
using FlightJournal.Web.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class PilotLinkPolicyTest
    {
        // Synthetic contact details only; never use real user data in tests
        private const string Email = "kim.test@example.invalid";
        private const string Phone = "+4500000101";
        private static readonly DateTime Now = new DateTime(2026, 6, 1, 12, 0, 0);

        private static ApplicationUser EmailUser(string email, bool confirmed = true)
        {
            return new ApplicationUser { UserName = "kim.test", Email = email, EmailConfirmed = confirmed };
        }

        private static ApplicationUser PhoneUser(string phone, bool confirmed = true)
        {
            return new ApplicationUser { UserName = "kim.test", PhoneNumber = phone, PhoneNumberConfirmed = confirmed };
        }

        private static Pilot PilotWith(string email = null, string phone = null, DateTime? exitDate = null)
        {
            return new Pilot { PilotId = 1, Name = "Test Pilot", Email = email, MobilNumber = phone, ExitDate = exitDate };
        }

        private static bool CanLink(ApplicationUser user, Pilot pilot)
        {
            return PilotLinkPolicy.CanLink(user, pilot, Now);
        }

        [TestMethod]
        public void Same_confirmed_email_is_a_match()
        {
            Assert.IsTrue(CanLink(EmailUser(Email), PilotWith(email: Email)));
        }

        [TestMethod]
        public void Email_match_ignores_case_and_spaces()
        {
            Assert.IsTrue(CanLink(EmailUser("Kim.Test@Example.invalid"), PilotWith(email: " kim.test@example.INVALID ")));
            Assert.IsTrue(CanLink(EmailUser(" kim.test@example.invalid"), PilotWith(email: "KIM.TEST@example.invalid")));
        }

        [TestMethod]
        public void Same_confirmed_phone_is_a_match()
        {
            Assert.IsTrue(CanLink(PhoneUser(Phone), PilotWith(phone: Phone)));
        }

        [TestMethod]
        public void Phone_match_ignores_spaces_and_international_prefix_form()
        {
            var forms = new[] { "+4500000101", "+45 00 00 01 01", "004500000101", "00 45 0000 0101" };
            foreach (var userForm in forms)
                foreach (var pilotForm in forms)
                    Assert.IsTrue(CanLink(PhoneUser(userForm), PilotWith(phone: pilotForm)), $"'{userForm}' and '{pilotForm}'");
        }

        [TestMethod]
        public void Pilot_without_shared_contact_is_not_a_match()
        {
            var user = EmailUser(Email);
            user.PhoneNumber = Phone;
            user.PhoneNumberConfirmed = true;

            Assert.IsFalse(CanLink(user, PilotWith("other.test@example.invalid", "+4500000102")));
            Assert.IsFalse(CanLink(user, PilotWith()));
        }

        [TestMethod]
        public void One_shared_contact_is_enough()
        {
            var user = EmailUser(Email);
            user.PhoneNumber = Phone;
            user.PhoneNumberConfirmed = true;

            Assert.IsTrue(CanLink(user, PilotWith(Email, "+4500000102")));
            Assert.IsTrue(CanLink(user, PilotWith("other.test@example.invalid", Phone)));
        }

        [TestMethod]
        public void Unconfirmed_contact_is_not_a_match()
        {
            Assert.IsFalse(CanLink(EmailUser(Email, confirmed: false), PilotWith(email: Email)));
            Assert.IsFalse(CanLink(PhoneUser(Phone, confirmed: false), PilotWith(phone: Phone)));
        }

        [TestMethod]
        public void Empty_contact_is_not_a_match()
        {
            var empty = new[] { null, "", "   " };
            foreach (var userValue in empty)
                foreach (var pilotValue in empty)
                {
                    var user = new ApplicationUser
                    {
                        UserName = "kim.test", Email = userValue, EmailConfirmed = true,
                        PhoneNumber = userValue, PhoneNumberConfirmed = true
                    };
                    Assert.IsFalse(CanLink(user, PilotWith(pilotValue, pilotValue)), $"'{userValue}' and '{pilotValue}'");
                }
        }

        [TestMethod]
        public void Phone_without_country_code_is_not_a_match()
        {
            Assert.IsFalse(CanLink(PhoneUser(Phone), PilotWith(phone: "00000101")));
            Assert.IsFalse(CanLink(PhoneUser("12340101"), PilotWith(phone: "12340101")));
        }

        [TestMethod]
        public void Phone_with_other_characters_is_not_a_match()
        {
            Assert.IsFalse(CanLink(PhoneUser("+45unknown"), PilotWith(phone: "+45unknown")));
            Assert.IsFalse(CanLink(PhoneUser("+"), PilotWith(phone: "+")));
        }

        [TestMethod]
        public void Phone_account_matches_on_phone_but_not_on_its_generated_email()
        {
            var user = new ApplicationUser
            {
                UserName = Phone, PhoneNumber = Phone, PhoneNumberConfirmed = true,
                Email = "1" + Email, EmailConfirmed = true
            };

            Assert.IsFalse(CanLink(user, PilotWith(email: "1" + Email)));
            Assert.IsTrue(CanLink(user, PilotWith(phone: Phone)));
        }

        [TestMethod]
        public void Expired_pilot_is_not_a_match()
        {
            Assert.IsFalse(CanLink(EmailUser(Email), PilotWith(email: Email, exitDate: Now.AddDays(-1))));
            Assert.IsFalse(CanLink(PhoneUser(Phone), PilotWith(phone: Phone, exitDate: Now.AddDays(-1))));
        }

        [TestMethod]
        public void Pilot_with_future_exit_date_is_a_match()
        {
            Assert.IsTrue(CanLink(EmailUser(Email), PilotWith(email: Email, exitDate: Now.AddDays(1))));
        }

        [TestMethod]
        public void Pilot_is_active_until_the_exit_date()
        {
            Assert.IsTrue(PilotLinkPolicy.IsActive(PilotWith(), Now));
            Assert.IsTrue(PilotLinkPolicy.IsActive(PilotWith(exitDate: Now), Now));
            Assert.IsTrue(PilotLinkPolicy.IsActive(PilotWith(exitDate: Now.AddDays(1)), Now));
            Assert.IsFalse(PilotLinkPolicy.IsActive(PilotWith(exitDate: Now.Date), Now));
            Assert.IsFalse(PilotLinkPolicy.IsActive(null, Now));
        }

        [TestMethod]
        public void Missing_user_or_pilot_is_not_a_match()
        {
            Assert.IsFalse(CanLink(null, PilotWith(Email, Phone)));
            Assert.IsFalse(CanLink(null, PilotWith()));
            Assert.IsFalse(CanLink(EmailUser(Email), null));
        }
    }
}
