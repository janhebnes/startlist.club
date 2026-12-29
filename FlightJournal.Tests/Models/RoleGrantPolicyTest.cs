using System;
using System.IO;
using System.Linq;
using FlightJournal.Web.Configuration;
using FlightJournal.Web.Models;
using FlightJournal.Web.Translations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class RoleGrantPolicyTest
    {
        private const string OnEdit = "By setting this mark you vouch that the address belongs to the person.";
        private const string OnCreate = "By creating the account you vouch that the address belongs to the person.";

        private static string Web => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "FlightJournal.Web"));

        [TestMethod]
        public void Confirmed_address_can_have_a_role()
        {
            Assert.AreEqual(RoleGrant.Allowed, RoleGrantPolicy.For(new ApplicationUser { UserName = "a@example.invalid", Email = "a@example.invalid", EmailConfirmed = true }));
        }

        [TestMethod]
        public void Unconfirmed_address_can_not_have_a_role()
        {
            Assert.AreEqual(RoleGrant.AddressNotConfirmed, RoleGrantPolicy.For(new ApplicationUser { UserName = "a@example.invalid", Email = "a@example.invalid" }));
        }

        [TestMethod]
        public void Sms_account_can_not_have_a_role_whatever_the_mark_says()
        {
            foreach (var mark in new[] { true, false })
                Assert.AreEqual(RoleGrant.SignsInBySms, RoleGrantPolicy.For(new ApplicationUser { UserName = "+4500123456", Email = "4500123456@sms.invalid", EmailConfirmed = mark }));
        }

        [TestMethod]
        public void Demo_accounts_can_have_their_roles()
        {
            foreach (var demo in Demo.GetDemoMembershipTemplates.Where(d => d.RoleName != ""))
                Assert.AreEqual(RoleGrant.Allowed, RoleGrantPolicy.For(new ApplicationUser
                {
                    // As the seed creates them
                    UserName = demo.Name, Email = demo.Name, EmailConfirmed = true, PasswordHash = "x", PhoneNumber = demo.PhoneNumber, PhoneNumberConfirmed = true
                }), demo.Name);
        }

        [TestMethod]
        public void Texts_exist_in_every_language()
        {
            foreach (var text in new[] { RoleGrantPolicy.SignsInBySmsText, RoleGrantPolicy.AddressNotConfirmedText, OnEdit, OnCreate })
            {
                foreach (var language in new[] { "da", "no", "sv" })
                    Assert.AreNotEqual(text, Texts(language).GetMessage(text), language);
                Assert.IsTrue(Texts("en").Messages.ContainsKey(text), "en: " + text);
            }
        }

        [TestMethod]
        public void Pages_show_what_the_mark_means()
        {
            StringAssert.Contains(File.ReadAllText(Path.Combine(Web, "Views", "UsersAdmin", "Edit.cshtml")), "@_(\"" + OnEdit + "\")");
            StringAssert.Contains(File.ReadAllText(Path.Combine(Web, "Views", "UsersAdmin", "Create.cshtml")), "@_(\"" + OnCreate + "\")");
        }

        private static Localization Texts(string language)
        {
            return new Localization(Path.Combine(Web, "Translations", language, "LC_MESSAGES", "messages.po"));
        }
    }
}
