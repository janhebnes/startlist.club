using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Mvc;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Extensions;
using FlightJournal.Web.Models;
using FlightJournal.Web.Translations;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.Owin.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SignInStatus = FlightJournal.Web.Models.SignInStatus;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// Creating accounts and giving roles in the user administration: a role needs a confirmed address, and the administrator's
    /// own mark is enough. Posts to the real pages with the real user manager, against the two LocalDB development databases,
    /// with tagged made-up rows that TestCleanup deletes again. Nothing is sent.
    /// </summary>
    [TestClass]
    public class RoleAdministrationTest
    {
        private const string Password = "made-up-password-1";
        private static readonly string[] Roles = { "Editor", "Manager", "Administrator" };

        private readonly List<int> _clubIds = new List<int>();
        private string _tag;
        private string _number;
        private string _email;
        private int _locationId;
        private int _pilotId;
        private string Club => "T" + _tag;
        private string OtherClub => "U" + _tag;
        private SignInApp _admin;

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
            Internationalization.IsSupported("en"); // reads its folder at first use, which only works without a web request here
        }

        [TestInitialize]
        public void TestInitialize()
        {
            _tag = Guid.NewGuid().ToString("N").Substring(0, 12);
            _number = "+4500" + (Math.Abs(Guid.NewGuid().GetHashCode()) % 1000000).ToString("D6");
            _email = $"member.{_tag}@example.invalid";
            var created = new DateTime(2000, 1, 1);
            using (var db = new FlightContext())
            {
                var location = db.Locations.Add(new Location
                {
                    Name = "Test " + _tag, ICAO = "XXXX",
                    CreatedTimestamp = created, LastUpdatedTimestamp = created, CreatedBy = "test", LastUpdatedBy = "test"
                });
                db.SaveChanges();
                _locationId = location.LocationId;
                foreach (var name in new[] { Club, OtherClub })
                {
                    var club = db.Clubs.Add(new Club { ShortName = name, Name = "Test club " + name, LocationId = _locationId });
                    db.SaveChanges();
                    _clubIds.Add(club.ClubId);
                }
            }
            _pilotId = AddPilot(_email);
            _admin = new SignInApp();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            using (var db = new ApplicationDbContext())
            {
                foreach (var user in db.Users.Where(u => u.Email.Contains(_tag) || u.UserName.Contains(_tag) || u.PhoneNumber == _number || u.UserName == _number).ToList())
                    db.Users.Remove(user);
                db.SaveChanges();
            }
            using (var db = new FlightContext())
            {
                db.Pilots.RemoveRange(db.Pilots.Where(p => _clubIds.Contains(p.ClubId)));
                db.SaveChanges();
                db.Clubs.RemoveRange(db.Clubs.Where(c => _clubIds.Contains(c.ClubId)));
                db.SaveChanges();
                db.Locations.RemoveRange(db.Locations.Where(l => l.LocationId == _locationId));
                db.SaveChanges();
            }
        }

        private int AddPilot(string email)
        {
            using (var db = new FlightContext())
            {
                var pilot = db.Pilots.Add(new Pilot { Name = "Test pilot " + _tag, ClubId = _clubIds[0], Email = email });
                db.SaveChanges();
                return pilot.PilotId;
            }
        }

        private static string Add(ApplicationUser user, params string[] roles)
        {
            user.SecurityStamp = Guid.NewGuid().ToString();
            using (var db = new ApplicationDbContext())
            {
                foreach (var name in roles)
                    user.Roles.Add(new IdentityUserRole { UserId = user.Id, RoleId = db.Roles.Single(r => r.Name == name).Id });
                db.Users.Add(user);
                db.SaveChanges();
            }
            return user.Id;
        }

        private ApplicationUser EmailAccount(bool mark = true)
        {
            return new ApplicationUser { UserName = _email, Email = _email, EmailConfirmed = mark, PasswordHash = new PasswordHasher().HashPassword(Password) };
        }

        private ApplicationUser SmsAccount()
        {
            return new ApplicationUser
            {
                UserName = _number, Email = _number.TrimStart('+') + "@sms.invalid", EmailConfirmed = true,
                PhoneNumber = _number, PhoneNumberConfirmed = true, TwoFactorEnabled = true
            };
        }

        /// <summary>An SMS account that was saved here before, which replaced the user name.</summary>
        private ApplicationUser SavedSmsAccount()
        {
            var address = _number.Last() + _email;
            return new ApplicationUser { UserName = address, Email = address, EmailConfirmed = true, PhoneNumber = _number, PhoneNumberConfirmed = true, TwoFactorEnabled = true };
        }

        /// <summary>The Edit page's form, posted directly.</summary>
        private ActionResult Save(string id, string email, bool mark, params string[] roles)
        {
            var form = new NameValueCollection { { "Id", id }, { "Email", email }, { "EmailConfirmed", mark ? "true" : "false" } };
            foreach (var role in roles)
                form.Add("SelectedRole", role);
            return _admin.Post<UsersAdminController>("Edit", form);
        }

        /// <summary>The account as stored now: everything the Edit page can change.</summary>
        private static string Stored(string id)
        {
            using (var db = new ApplicationDbContext())
            {
                var user = db.Users.Single(u => u.Id == id);
                return $"{user.UserName} {user.Email} {user.EmailConfirmed} {user.SecurityStamp} [{RolesOf(id)}]";
            }
        }

        private static ApplicationUser Account(string id)
        {
            using (var db = new ApplicationDbContext())
                return db.Users.Single(u => u.Id == id);
        }

        private static string RolesOf(string id)
        {
            using (var db = new ApplicationDbContext())
            {
                var ids = db.Users.Single(u => u.Id == id).Roles.Select(r => r.RoleId).ToList();
                return string.Join(",", db.Roles.Where(r => ids.Contains(r.Id)).Select(r => r.Name).ToList().OrderBy(n => n));
            }
        }

        private static void AssertSaved(ActionResult result)
        {
            Assert.IsInstanceOfType(result, typeof(RedirectToRouteResult), Error(result));
        }

        private static string Error(ActionResult result)
        {
            var view = result as ViewResult;
            return view == null ? "" : string.Join(" ", view.ViewData.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        /// <summary>The page comes back with its content and the reason, and nothing was saved.</summary>
        private static void AssertRefused(string reason, string id, Func<ActionResult> save)
        {
            var before = Stored(id);

            var result = save();

            Assert.AreEqual(before, Stored(id), "Nothing changed");
            Assert.IsInstanceOfType(result, typeof(ViewResult));
            Assert.AreEqual(reason, Error(result));
            var page = ((ViewResult)result).Model as EditUserViewModel;
            Assert.IsNotNull(page, "The page has its content");
            Assert.AreEqual(id, page.Id);
            CollectionAssert.AreEquivalent(Roles, page.RolesList.Select(r => r.Value).ToArray());
        }

        // ---- The whole way: create, give the role, sign in as the person

        private void CreateGiveRoleAndSignIn(string role, bool markMissing)
        {
            // Create. The mark is set, and Edit opens
            var created = _admin.Post<UsersAdminController>("Create", new NameValueCollection
            {
                { "Email", _email }, { "Password", Password }, { "ConfirmPassword", Password }
            }) as RedirectToRouteResult;
            Assert.IsNotNull(created);
            Assert.AreEqual("Edit", created.RouteValues["action"]);
            var id = (string)created.RouteValues["id"];
            Assert.IsTrue(Account(id).EmailConfirmed);
            if (markMissing)
                using (var db = new ApplicationDbContext())
                {
                    db.Users.Single(u => u.Id == id).EmailConfirmed = false;
                    db.SaveChanges();
                }

            var page = (EditUserViewModel)((ViewResult)_admin.Get<UsersAdminController>("Edit", new NameValueCollection { { "id", id } })).Model;
            Assert.AreEqual(_email, page.Email);
            Assert.AreEqual(!markMissing, page.EmailConfirmed);

            // The mark and the role in one save
            AssertSaved(Save(id, _email, true, role));
            Assert.AreEqual(role, RolesOf(id));

            // Sign in as the person and open Settings once
            var person = new SignInApp();
            Assert.AreEqual(SignInStatus.Success, person.TypePassword(_email, Password));
            Assert.IsNotNull(person.Visitor());
            Assert.IsFalse(person.OnClubPage(Club, u => u.IsEditor()), "Not linked to the pilot yet");
            var settings = (PartialViewResult)person.Get<ManageController>("ManagePilotBindingPartial");
            Assert.AreEqual(_pilotId, ((ManagePilotBindingViewModel)settings.Model).CurrentPilotBinding.PilotId);

            // The role works in the pilot's club only
            Assert.IsTrue(person.OnClubPage(Club, u => u.IsEditor()));
            Assert.AreEqual(role == "Manager", person.OnClubPage(Club, u => u.IsManager()));
            Assert.IsFalse(person.OnClubPage(OtherClub, u => u.IsEditor()));
            Assert.IsFalse(person.OnClubPage(OtherClub, u => u.IsManager()));

            Assert.AreEqual(0, _admin.Mail.Count + person.Mail.Count, "No mail is needed");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_user_gets_the_manager_role_and_can_use_it()
        {
            CreateGiveRoleAndSignIn("Manager", false);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_user_gets_the_editor_role_and_can_use_it()
        {
            CreateGiveRoleAndSignIn("Editor", false);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Mark_and_role_can_be_set_in_the_same_save()
        {
            CreateGiveRoleAndSignIn("Manager", true);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_link_with_a_mark_set_by_hand()
        {
            var id = Add(EmailAccount(mark: false));
            AssertSaved(Save(id, _email, true));
            var other = AddPilot(_email);
            var person = new SignInApp();
            person.TypePassword(_email, Password);

            // Several: the person chooses
            var several = (ManagePilotBindingViewModel)((PartialViewResult)person.Get<ManageController>("ManagePilotBindingPartial")).Model;
            Assert.IsNull(several.CurrentPilotBinding);
            CollectionAssert.AreEquivalent(new[] { _pilotId, other }, several.PotentialPilotBindings.Select(p => p.PilotId).ToArray());

            // None
            SetPilotAddresses("someone.else." + _email);
            var none = (ManagePilotBindingViewModel)((PartialViewResult)person.Get<ManageController>("ManagePilotBindingPartial")).Model;
            Assert.IsNull(none.CurrentPilotBinding);
            Assert.AreEqual(0, none.PotentialPilotBindings.Count);
            Assert.IsNull(Account(id).BoundToPilotId);
        }

        private void SetPilotAddresses(string email)
        {
            using (var db = new FlightContext())
            {
                foreach (var pilot in db.Pilots.Where(p => _clubIds.Contains(p.ClubId)))
                    pilot.Email = email;
                db.SaveChanges();
            }
        }

        // ---- Refused

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_can_not_get_a_role()
        {
            var id = Add(SmsAccount());
            foreach (var role in Roles)
                foreach (var mark in new[] { true, false })
                    AssertRefused(RoleGrantPolicy.SignsInBySmsText, id, () => Save(id, _email, mark, role));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_saved_earlier_can_not_get_a_role()
        {
            var id = Add(SavedSmsAccount());
            foreach (var role in Roles)
                AssertRefused(RoleGrantPolicy.SignsInBySmsText, id, () => Save(id, _email, true, role));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Account_without_the_mark_can_not_get_a_role()
        {
            var id = Add(EmailAccount(mark: false));
            foreach (var role in Roles)
                AssertRefused(RoleGrantPolicy.AddressNotConfirmedText, id, () => Save(id, _email, false, role));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Mark_can_not_be_removed_while_a_role_is_ticked()
        {
            var id = Add(EmailAccount(), "Manager", "Editor");

            AssertRefused(RoleGrantPolicy.AddressNotConfirmedText, id, () => Save(id, _email, false, "Manager", "Editor"));
            AssertRefused(RoleGrantPolicy.AddressNotConfirmedText, id, () => Save(id, _email, false, "Editor"));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Address_can_not_be_changed_without_the_mark_while_a_role_is_ticked()
        {
            var id = Add(EmailAccount(), "Manager");

            AssertRefused(RoleGrantPolicy.AddressNotConfirmedText, id, () => Save(id, "new." + _email, false, "Manager"));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Invalid_or_taken_address_is_refused()
        {
            var id = Add(EmailAccount(), "Manager");
            Add(new ApplicationUser { UserName = "taken." + _email, Email = "taken." + _email, EmailConfirmed = true });
            var before = Stored(id);

            foreach (var address in new[] { "taken." + _email, "not an address", "" })
            {
                var result = Save(id, address, true, "Manager", "Editor");
                Assert.AreNotEqual("", Error(result), address);
                Assert.IsNotNull(((ViewResult)result).Model, address);
                Assert.AreEqual(before, Stored(id), address);
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Every_way_to_add_a_role_follows_the_rule()
        {
            var sms = Add(SmsAccount());
            var unmarked = Add(EmailAccount(mark: false));
            foreach (var id in new[] { sms, unmarked })
            {
                var before = Stored(id);
                Assert.IsFalse(_admin.Request((c, manager, h) => manager.AddUserToRolesAsync(id, new[] { "Manager" })).Succeeded, "AddUserToRolesAsync");
                Assert.IsFalse(_admin.Request((c, manager, h) => manager.AddToRoleAsync(id, "Manager")).Succeeded, "AddToRoleAsync");
                Assert.IsFalse(_admin.Request((c, manager, h) => manager.AddToRolesAsync(id, "Manager", "Editor")).Succeeded, "AddToRolesAsync");
                Assert.AreEqual(before, Stored(id));
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Every_way_to_add_a_role_works_with_the_mark()
        {
            var id = Add(EmailAccount());

            Assert.IsTrue(_admin.Request((c, manager, h) => manager.AddUserToRolesAsync(id, new[] { "Editor" })).Succeeded);
            Assert.IsTrue(_admin.Request((c, manager, h) => manager.AddToRoleAsync(id, "Manager")).Succeeded);
            Assert.IsTrue(_admin.Request((c, manager, h) => manager.AddToRolesAsync(id, "Administrator")).Succeeded);

            Assert.AreEqual("Administrator,Editor,Manager", RolesOf(id));
        }

        // ---- Saved

        [TestMethod]
        [TestCategory("Integration")]
        public void Address_of_an_account_with_a_role_can_be_changed_with_the_mark()
        {
            var id = Add(EmailAccount(), "Manager");
            var stamp = Account(id).SecurityStamp;

            AssertSaved(Save(id, "new." + _email, true, "Manager"));

            Assert.AreEqual("new." + _email, Account(id).Email);
            Assert.AreEqual("new." + _email, Account(id).UserName);
            Assert.IsTrue(Account(id).EmailConfirmed);
            Assert.AreEqual("Manager", RolesOf(id));
            Assert.AreNotEqual(stamp, Account(id).SecurityStamp);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Address_can_be_changed_without_the_mark_when_there_is_no_role()
        {
            var id = Add(EmailAccount(), "Manager");
            var stamp = Account(id).SecurityStamp;

            AssertSaved(Save(id, "new." + _email, false));

            Assert.AreEqual("new." + _email, Account(id).Email);
            Assert.IsFalse(Account(id).EmailConfirmed);
            Assert.AreEqual("", RolesOf(id));
            Assert.AreNotEqual(stamp, Account(id).SecurityStamp);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Mark_and_roles_can_be_removed_together()
        {
            var id = Add(EmailAccount(), "Manager", "Editor");
            var stamp = Account(id).SecurityStamp;

            AssertSaved(Save(id, _email, false));

            Assert.IsFalse(Account(id).EmailConfirmed);
            Assert.AreEqual("", RolesOf(id));
            Assert.AreNotEqual(stamp, Account(id).SecurityStamp);
            Assert.AreEqual(SignInStatus.UnConfirmed, new SignInApp().TypePassword(_email, Password));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Roles_can_be_exchanged_in_one_save()
        {
            var id = Add(EmailAccount(), "Manager");

            AssertSaved(Save(id, _email, true, "Editor"));

            Assert.AreEqual("Editor", RolesOf(id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Capital_letters_and_spaces_are_not_a_change_of_address()
        {
            var id = Add(EmailAccount(), "Manager");
            var before = Stored(id);

            AssertSaved(Save(id, " " + _email.ToUpperInvariant() + " ", true, "Manager"));

            Assert.AreEqual(before, Stored(id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Posted_name_address_and_mark_are_ignored_for_an_sms_account()
        {
            var id = Add(SmsAccount(), "Manager");
            var before = Stored(id);

            AssertSaved(_admin.Post<UsersAdminController>("Edit", new NameValueCollection
            {
                { "Id", id }, { "UserName", _email }, { "Email", _email }, { "EmailConfirmed", "false" }, { "SelectedRole", "Manager" }
            }));

            Assert.AreEqual(before, Stored(id));
        }

        // ---- Roles can always be removed

        [TestMethod]
        [TestCategory("Integration")]
        public void Roles_can_be_removed_from_every_kind_of_account()
        {
            var noAddress = EmailAccount();
            noAddress.UserName = "none." + _tag;
            noAddress.Email = null;
            var invalid = EmailAccount();
            invalid.UserName = invalid.Email = "not an address " + _tag;
            var first = EmailAccount();
            first.UserName = "first." + _tag;
            var duplicate = EmailAccount(mark: false);
            duplicate.UserName = "duplicate." + _tag;

            foreach (var user in new[] { SmsAccount(), SavedSmsAccount(), first, duplicate, invalid, noAddress })
            {
                var id = Add(user, "Manager", "Editor");

                AssertSaved(Save(id, user.Email ?? "", user.EmailConfirmed, "Editor"));
                Assert.AreEqual("Editor", RolesOf(id), user.UserName);
                AssertSaved(Save(id, user.Email ?? "", user.EmailConfirmed));

                Assert.AreEqual("", RolesOf(id), user.UserName);
                Assert.AreEqual(user.UserName, Account(id).UserName);
                Assert.AreEqual(user.Email, Account(id).Email);
                Assert.AreEqual(user.EmailConfirmed, Account(id).EmailConfirmed);
            }
        }

        // ---- Links and sessions from before

        private void AssertLinksAndSessionStop(Action<string> change, string emailAfter)
        {
            var id = Add(EmailAccount());
            var confirm = _admin.Request((c, manager, h) => manager.GenerateEmailConfirmationTokenAsync(id));
            var reset = _admin.Request((c, manager, h) => manager.GeneratePasswordResetTokenAsync(id));
            var session = new SignInApp();
            session.Request(async (context, manager, helper) =>
            {
                var identity = await manager.CreateIdentityAsync(await manager.FindByIdAsync(id), DefaultAuthenticationTypes.ApplicationCookie);
                var now = DateTimeOffset.UtcNow;
                context.Authentication.SignIn(new AuthenticationProperties { IssuedUtc = now.AddMinutes(-31), ExpiresUtc = now.AddDays(1) }, identity);
                return true;
            });

            change(id);

            Assert.AreEqual(emailAfter, Account(id).Email);
            Assert.IsNull(session.Visitor(), "The open session ends at the next check");
            Assert.IsFalse(_admin.Request((c, manager, h) => manager.ConfirmEmailAsync(id, confirm)).Succeeded, "Earlier confirmation link");
            Assert.IsFalse(_admin.Request((c, manager, h) => manager.ResetPasswordAsync(id, reset, "another-password")).Succeeded, "Earlier reset link");
            Assert.IsFalse(Account(id).EmailConfirmed);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Earlier_links_and_sessions_stop_when_the_address_changes()
        {
            AssertLinksAndSessionStop(id => AssertSaved(Save(id, "new." + _email, false)), "new." + _email);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Earlier_links_and_sessions_stop_when_the_mark_is_removed()
        {
            AssertLinksAndSessionStop(id => AssertSaved(Save(id, _email, false)), _email);
        }
    }
}
