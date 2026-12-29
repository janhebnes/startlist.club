using System;
using System.Collections.Generic;
using System.Linq;
using FlightJournal.Web.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class ClubRoleOverviewTest
    {
        private static readonly DateTime Now = new DateTime(2020, 6, 15, 12, 0, 0);

        private readonly List<ClubRoleAccount> _accounts = new List<ClubRoleAccount>();
        private readonly List<ClubRolePilot> _pilots = new List<ClubRolePilot>();
        private readonly List<Club> _clubs = new List<Club>
        {
            new Club { ClubId = 1, ShortName = "ALFA", Name = "Alfa Test Club", Visible = true },
            new Club { ClubId = 2, ShortName = "BETA", Name = "Beta Test Club", Visible = true },
            new Club { ClubId = 3, ShortName = "HIDDEN", Name = "Hidden Test Club", Visible = false }
        };

        /// <summary>An ordinary account, linked to a pilot of the club unless the club is 0.</summary>
        private ClubRoleAccount Add(string name, int club, bool manager = false, bool editor = false, DateTime? exit = null)
        {
            var account = new ClubRoleAccount
            {
                Id = name, UserName = name + "@example.com", Email = name + "@example.com", EmailConfirmed = true, HasPassword = true,
                LastLogon = Now.AddDays(-1), IsManager = manager, IsEditor = editor
            };
            _accounts.Add(account);
            if (club > 0)
            {
                var pilot = new ClubRolePilot
                {
                    PilotId = 100 + _pilots.Count, Name = "Test " + name, Email = account.Email, ExitDate = exit, ClubId = club,
                    ClubShortName = _clubs.Single(c => c.ClubId == club).ShortName
                };
                _pilots.Add(pilot);
                account.BoundToPilotId = pilot.PilotId.ToString();
            }
            return account;
        }

        /// <summary>An account as the SMS sign-in creates it: the number as user name and its last digit before the pilot's address.</summary>
        private ClubRoleAccount AddSms(string name, int club)
        {
            var account = Add(name, club, manager: true);
            account.UserName = "+4500000007";
            account.Email = "7" + name + "@example.com";
            account.PhoneNumber = "+4500000007";
            account.PhoneNumberConfirmed = true;
            account.HasPassword = false;
            return account;
        }

        private ClubRoleOverview Build() => ClubRoleOverview.Build(_accounts, _pilots, _clubs, Now);

        private ClubRoleRow Row(string id) => Build().Rows.Single(r => r.Account.Id == id);

        private List<string> Managers() => Build().MailList(true, false).Addresses;

        [TestMethod]
        public void BothRoles_OneRow_OneAddress()
        {
            Add("both", 1, manager: true, editor: true);

            var overview = Build();

            Assert.AreEqual(1, overview.Rows.Count);
            foreach (var list in new[] { overview.MailList(true, false), overview.MailList(false, true), overview.MailList(true, true) })
                CollectionAssert.AreEqual(new[] { "both@example.com" }, list.Addresses);
        }

        [TestMethod]
        public void AccountWithoutEitherRole_IsNotShown()
        {
            Add("pilot", 1);

            Assert.AreEqual(0, Build().Rows.Count);
        }

        [TestMethod]
        public void MailList_FollowsTheChosenRoles()
        {
            Add("manager", 1, manager: true);
            Add("editor", 1, editor: true);

            var overview = Build();

            CollectionAssert.AreEqual(new[] { "manager@example.com" }, overview.MailList(true, false).Addresses);
            CollectionAssert.AreEqual(new[] { "editor@example.com" }, overview.MailList(false, true).Addresses);
            CollectionAssert.AreEquivalent(new[] { "manager@example.com", "editor@example.com" }, overview.MailList(true, true).Addresses);
            Assert.AreEqual("manager@example.com", overview.MailList(true, false).Text);
        }

        [TestMethod]
        public void MailList_EachAddressOnce_WhateverTheCase()
        {
            Add("one", 1, manager: true);
            Add("two", 2, manager: true).Email = "ONE@example.com";

            Assert.AreEqual(1, Managers().Count);
        }

        [TestMethod]
        public void MailList_IsSeparatedBySemicolons()
        {
            Add("one", 1, manager: true);
            Add("two", 2, manager: true);

            Assert.AreEqual("one@example.com; two@example.com", Build().MailList(true, false).Text);
        }

        [TestMethod]
        public void NoPilot_ShownWithReason_NotInTheMailList()
        {
            Add("unlinked", 0, manager: true);
            Add("deleted", 0, manager: true).BoundToPilotId = "999";
            Add("invalid", 0, manager: true).BoundToPilotId = "abc";

            var overview = Build();

            Assert.AreEqual(3, overview.Rows.Count);
            Assert.IsTrue(overview.Rows.All(r => r.Status == ClubRoleStatus.NoPilot && r.Pilot == null));
            Assert.AreEqual(0, overview.MailList(true, true).Addresses.Count);
        }

        [TestMethod]
        public void MembershipEnded_ShownWithClubAndDate_NotInTheMailList()
        {
            Add("former", 1, manager: true, exit: Now.AddDays(-30));

            var row = Row("former");

            Assert.AreEqual(ClubRoleStatus.MembershipEnded, row.Status);
            Assert.AreEqual("ALFA", row.Pilot.ClubShortName);
            Assert.AreEqual(Now.AddDays(-30), row.Pilot.ExitDate);
            Assert.AreEqual(0, Managers().Count);
        }

        [TestMethod]
        public void MembershipEndsLater_StillWorks()
        {
            Add("leaving", 1, manager: true, exit: Now.AddDays(1));

            Assert.AreEqual(ClubRoleStatus.Active, Row("leaving").Status);
            Assert.AreEqual(1, Managers().Count);
        }

        [TestMethod]
        public void UnconfirmedAddress_LeftOutAndCounted()
        {
            Add("unconfirmed", 1, manager: true).EmailConfirmed = false;
            Add("confirmed", 1, manager: true);

            var list = Build().MailList(true, false);

            CollectionAssert.AreEqual(new[] { "confirmed@example.com" }, list.Addresses);
            Assert.AreEqual(1, list.Unconfirmed);
            Assert.AreEqual(0, list.Generated);
        }

        [TestMethod]
        public void LeftOut_CountsOnlyWorkingRolesOfTheChosenKind()
        {
            Add("editor", 1, editor: true).EmailConfirmed = false;
            Add("former", 1, manager: true, exit: Now.AddDays(-1)).EmailConfirmed = false;

            Assert.AreEqual(0, Build().MailList(true, false).Unconfirmed);
            Assert.AreEqual(1, Build().MailList(false, true).Unconfirmed);
        }

        [TestMethod]
        public void SmsAccount_LeftOutAndCounted()
        {
            AddSms("sms", 1);

            var overview = Build();

            Assert.IsTrue(overview.Rows.Single().HasGeneratedEmail);
            Assert.AreEqual(ClubRoleStatus.Active, overview.Rows.Single().Status);
            Assert.AreEqual(0, overview.MailList(true, false).Addresses.Count);
            Assert.AreEqual(1, overview.MailList(true, false).Generated);
        }

        [TestMethod]
        public void SmsAccount_NumberTypedWithoutCountryCode_IsRecognised()
        {
            AddSms("sms", 1).UserName = "00000007";

            Assert.IsTrue(Row("sms").HasGeneratedEmail);
        }

        [TestMethod]
        public void SmsAccount_SavedOnTheEditPage_IsStillRecognised()
        {
            // Saving an account there replaces the user name with the address
            var account = AddSms("sms", 1);
            account.UserName = account.Email;

            Assert.IsTrue(Row("sms").HasGeneratedEmail);
        }

        [TestMethod]
        public void SmsAccount_SavedOnTheEditPage_PilotAddressChangedSince_IsStillRecognised()
        {
            var account = AddSms("sms", 1);
            account.UserName = account.Email;
            _pilots.Single().Email = "new@example.com";

            Assert.IsTrue(Row("sms").HasGeneratedEmail);
        }

        [TestMethod]
        public void SmsAccount_SavedOnTheEditPage_NumberAndPasswordChangedSince_IsStillRecognised()
        {
            var account = AddSms("sms", 1);
            account.UserName = account.Email;
            account.PhoneNumber = "+4500000003";
            account.HasPassword = true;

            Assert.IsTrue(Row("sms").HasGeneratedEmail);
        }

        [TestMethod]
        public void SmsAccount_GivenARealAddressOnTheEditPage_IsInTheMailList()
        {
            var account = AddSms("sms", 1);
            account.UserName = account.Email = "real@example.com";

            Assert.IsFalse(Row("sms").HasGeneratedEmail);
            CollectionAssert.AreEqual(new[] { "real@example.com" }, Managers());
        }

        [TestMethod]
        public void OrdinaryAddressStartingWithADigit_IsNotGenerated()
        {
            var account = Add("7ordinary", 1, manager: true);
            account.PhoneNumber = "+4500000007";
            account.PhoneNumberConfirmed = true;
            Assert.IsFalse(Row("7ordinary").HasGeneratedEmail, "Has a password");

            account.HasPassword = false;
            account.HasExternalLogin = true;
            Assert.IsFalse(Row("7ordinary").HasGeneratedEmail, "Signs in with an external account");
        }

        [TestMethod]
        public void AccountWithoutAddress_DoesNotFail_AndIsNotInTheMailList()
        {
            var account = Add("empty", 1, manager: true);
            account.Email = null;

            Assert.AreEqual(1, Build().Rows.Count);
            Assert.AreEqual(0, Managers().Count);
        }

        [TestMethod]
        public void LastLogon_MarkedWhenOlderThanTwelveMonths_NotWhenNever()
        {
            Add("recent", 1, manager: true).LastLogon = Now.AddMonths(-12);
            Add("old", 1, manager: true).LastLogon = Now.AddMonths(-12).AddDays(-1);
            Add("never", 1, manager: true).LastLogon = null;

            Assert.IsFalse(Row("recent").IsLastLogonOld);
            Assert.IsTrue(Row("old").IsLastLogonOld);
            Assert.IsFalse(Row("never").IsLastLogonOld);
        }

        [TestMethod]
        public void Rows_SortedByClubThenRole_WithoutClubLast()
        {
            Add("x", 0, manager: true);
            Add("b-editor", 2, editor: true);
            Add("b-manager", 2, manager: true);
            Add("a-editor", 1, editor: true);
            Add("a-both", 1, manager: true, editor: true);

            CollectionAssert.AreEqual(new[] { "a-both", "a-editor", "b-manager", "b-editor", "x" }, Build().Rows.Select(r => r.Account.Id).ToList());
        }

        [TestMethod]
        public void ClubsWithoutManager_VisibleClubsWhereNobodyHasAWorkingManagerRole()
        {
            Add("editor", 1, editor: true);
            Add("former", 1, manager: true, exit: Now.AddDays(-1));
            Add("manager", 2, manager: true);

            CollectionAssert.AreEqual(new[] { "ALFA" }, Build().ClubsWithoutManager.Select(c => c.ShortName).ToList());
        }

        [TestMethod]
        public void ClubsWithoutManager_AManagerReachableOnlyBySms_StillCounts()
        {
            AddSms("sms", 1);

            CollectionAssert.AreEqual(new[] { "BETA" }, Build().ClubsWithoutManager.Select(c => c.ShortName).ToList());
        }
    }
}
