using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class SmsAccountTest
    {
        private const string Number = "+4500123456";

        /// <summary>Saved in the user administration, which replaced the user name with the address.</summary>
        private static ApplicationUser Saved => new ApplicationUser
        {
            UserName = "6pilot@example.invalid", Email = "6pilot@example.invalid", PhoneNumber = Number, PhoneNumberConfirmed = true
        };

        [TestMethod]
        public void Phone_number_as_user_name()
        {
            Assert.IsTrue(SmsAccount.Is(new ApplicationUser { UserName = Number }));
            Assert.IsTrue(SmsAccount.Is(new ApplicationUser { UserName = Number, Email = "pilot@example.invalid", PasswordHash = "x" }));
        }

        [TestMethod]
        public void Address_made_for_sms_accounts()
        {
            Assert.IsTrue(SmsAccount.Is(new ApplicationUser { UserName = "4500123456@sms.invalid", Email = "4500123456@sms.invalid" }));
            Assert.IsTrue(SmsAccount.Is(new ApplicationUser { UserName = "x", Email = "4500123456@SMS.INVALID" }));
            Assert.IsFalse(SmsAccount.Is(new ApplicationUser { UserName = "a@notsms.invalid", Email = "a@notsms.invalid" }));
            Assert.AreEqual("4500123456@sms.invalid", SmsAccount.AddressFor(Number));
        }

        [TestMethod]
        public void Account_saved_with_the_earlier_address_as_user_name()
        {
            Assert.IsTrue(SmsAccount.Is(Saved));
        }

        [TestMethod]
        public void Saved_account_needs_every_sign()
        {
            var password = Saved;
            password.PasswordHash = "x";
            var external = Saved;
            external.Logins.Add(new IdentityUserLogin { LoginProvider = "Test", ProviderKey = "1" });
            var unconfirmed = Saved;
            unconfirmed.PhoneNumberConfirmed = false;
            var otherDigit = Saved;
            otherDigit.PhoneNumber = "+4500123457";
            var noNumber = Saved;
            noNumber.PhoneNumber = null;

            Assert.IsFalse(SmsAccount.Is(password), "password");
            Assert.IsFalse(SmsAccount.Is(external), "external login");
            Assert.IsFalse(SmsAccount.Is(unconfirmed), "unconfirmed number");
            Assert.IsFalse(SmsAccount.Is(otherDigit), "another digit");
            Assert.IsFalse(SmsAccount.Is(noNumber), "no number");
        }

        [TestMethod]
        public void Ordinary_addresses()
        {
            Assert.IsFalse(SmsAccount.Is(new ApplicationUser { UserName = "6pilot@example.invalid", Email = "6pilot@example.invalid", PasswordHash = "x" }), "starts with a digit");
            Assert.IsFalse(SmsAccount.Is(new ApplicationUser { UserName = "+pilot@example.invalid", Email = "+pilot@example.invalid", PasswordHash = "x" }), "starts with +");
        }

        [TestMethod]
        public void Account_just_created_by_forgot_password()
        {
            Assert.IsFalse(SmsAccount.Is(new ApplicationUser
            {
                UserName = "6pilot@example.invalid", Email = "6pilot@example.invalid", EmailConfirmed = true,
                PhoneNumber = "", PhoneNumberConfirmed = false, TwoFactorEnabled = false
            }));
        }

        [TestMethod]
        public void Missing_values()
        {
            Assert.IsFalse(SmsAccount.Is(null));
            Assert.IsFalse(SmsAccount.Is(new ApplicationUser()));
        }
    }
}
