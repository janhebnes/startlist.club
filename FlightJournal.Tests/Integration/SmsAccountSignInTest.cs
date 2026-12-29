using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.AspNet.Identity.Owin;
using Microsoft.Owin.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SignInStatus = FlightJournal.Web.Models.SignInStatus;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// Rules for accounts that sign in by SMS, and that e-mail accounts are unchanged. Runs the app's sign-in setup against the
    /// two LocalDB development databases, with tagged made-up rows that TestCleanup deletes again. Nothing is sent.
    /// </summary>
    [TestClass]
    public class SmsAccountSignInTest
    {
        private const string Password = "made-up-password-1";
        private static readonly string[] Roles = { "Editor", "Manager", "Administrator" };

        private readonly List<string> _userIds = new List<string>();
        private string _tag;
        private string _number;
        private string _pilotEmail;
        private int _pilotId;
        private int _clubId;
        private int _locationId;
        private SignInApp _app;

        /// <summary>The address given to accounts until now: the last digit of the number and the pilot's address.</summary>
        private string EarlierAddress => _number.Substring(_number.Length - 1) + _pilotEmail;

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
            // No Danish number starts with 0
            _number = "+4500" + (Math.Abs(Guid.NewGuid().GetHashCode()) % 1000000).ToString("D6");
            _pilotEmail = $"pilot.{_tag}@example.invalid";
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
                var club = db.Clubs.Add(new Club { ShortName = "T" + _tag, Name = "Test club " + _tag, LocationId = _locationId });
                db.SaveChanges();
                _clubId = club.ClubId;
                var pilot = db.Pilots.Add(new Pilot { Name = "Test pilot " + _tag, ClubId = _clubId, MobilNumber = _number, Email = _pilotEmail });
                db.SaveChanges();
                _pilotId = pilot.PilotId;
            }
            _app = new SignInApp();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            var boundTo = _pilotId.ToString(CultureInfo.InvariantCulture);
            using (var db = new ApplicationDbContext())
            {
                foreach (var user in db.Users.Where(u => _userIds.Contains(u.Id) || u.BoundToPilotId == boundTo).ToList())
                    db.Users.Remove(user);
                db.SaveChanges();
            }
            using (var db = new FlightContext())
            {
                db.Pilots.RemoveRange(db.Pilots.Where(p => p.PilotId == _pilotId));
                db.SaveChanges();
                db.Clubs.RemoveRange(db.Clubs.Where(c => c.ClubId == _clubId));
                db.SaveChanges();
                db.Locations.RemoveRange(db.Locations.Where(l => l.LocationId == _locationId));
                db.SaveChanges();
            }
        }

        private string Add(ApplicationUser user, params string[] roles)
        {
            user.SecurityStamp = Guid.NewGuid().ToString();
            user.BoundToPilotId = _pilotId.ToString(CultureInfo.InvariantCulture);
            using (var db = new ApplicationDbContext())
            {
                foreach (var name in roles)
                    user.Roles.Add(new IdentityUserRole { UserId = user.Id, RoleId = db.Roles.Single(r => r.Name == name).Id });
                db.Users.Add(user);
                db.SaveChanges();
            }
            _userIds.Add(user.Id);
            return user.Id;
        }

        /// <summary>An SMS account as created until now.</summary>
        private ApplicationUser SmsAccount()
        {
            return new ApplicationUser
            {
                UserName = _number, Email = EarlierAddress, PhoneNumber = _number, PhoneNumberConfirmed = true, TwoFactorEnabled = true, EmailConfirmed = true
            };
        }

        /// <summary>An SMS account that has been saved in the user administration, which replaced the user name.</summary>
        private ApplicationUser SavedSmsAccount()
        {
            var user = SmsAccount();
            user.UserName = user.Email;
            return user;
        }

        /// <summary>An ordinary account with a password, a confirmed phone number and a second factor.</summary>
        private ApplicationUser EmailAccount(bool secondFactor = true)
        {
            var email = $"member.{_tag}@example.invalid";
            return new ApplicationUser
            {
                UserName = email, Email = email, PasswordHash = new PasswordHasher().HashPassword(Password),
                PhoneNumber = _number, PhoneNumberConfirmed = true, TwoFactorEnabled = secondFactor, EmailConfirmed = true
            };
        }

        private void SignInBySms()
        {
            Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, _app.TypeNumber(_number));
            Assert.IsNull(_app.Visitor(), "Not signed in before the code");
            Assert.IsTrue(_app.AskForCode("PhoneCode"));
            Assert.AreEqual(_number, _app.Sms.Last().Destination);
            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", SignInApp.CodeIn(_app.Sms.Last())));
        }

        private string[] VisitorRoles()
        {
            var visitor = _app.Visitor();
            Assert.IsNotNull(visitor, "Signed in");
            return Roles.Where(visitor.IsInRole).ToArray();
        }

        // ---- Signing in by SMS

        [TestMethod]
        [TestCategory("Integration")]
        public void Existing_sms_account_signs_in_with_the_code()
        {
            var id = Add(SmsAccount());

            SignInBySms();

            Assert.AreEqual(id, _app.Visitor().Identity.GetUserId());
            Assert.AreEqual(0, _app.Mail.Count);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_sms_account_signs_in_with_the_code()
        {
            SignInBySms();

            Assert.AreEqual(_number, _app.Visitor().Identity.GetUserName());
            // And again, now that the account exists
            _app = new SignInApp();
            SignInBySms();
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_sms_account_gets_an_address_that_receives_no_mail()
        {
            _app.TypeNumber(_number);

            using (var db = new ApplicationDbContext())
                Assert.AreEqual(_number.TrimStart('+') + "@sms.invalid", db.Users.Single(u => u.UserName == _number).Email);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_sms_account_does_not_need_the_pilots_address()
        {
            using (var db = new FlightContext())
            {
                db.Pilots.Single(p => p.PilotId == _pilotId).Email = null;
                db.SaveChanges();
            }

            SignInBySms();

            Assert.IsNotNull(_app.Visitor());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Wrong_sms_code_does_not_sign_in()
        {
            Add(SmsAccount());
            _app.TypeNumber(_number);
            _app.AskForCode("PhoneCode");
            var right = SignInApp.CodeIn(_app.Sms.Last());

            Assert.AreEqual(SignInStatus.Failure, _app.TypeCode("PhoneCode", right == "123456" ? "654321" : "123456"));
            Assert.IsNull(_app.Visitor());
        }

        // ---- The code comes by SMS only

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_does_not_sign_in_with_a_code_by_mail()
        {
            Add(SmsAccount());
            _app.TypeNumber(_number);
            _app.AskForCode("EmailCode");

            // Ask for the code and type it, as the pages do
            if (_app.Mail.Any())
                _app.TypeCode("EmailCode", SignInApp.CodeIn(_app.Mail.Last()));

            Assert.IsNull(_app.Visitor(), "Only the code by SMS signs in");
            Assert.AreEqual(0, _app.Mail.Count, "No mail is sent");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Right_mail_code_is_refused_for_an_sms_account()
        {
            var id = Add(SmsAccount());
            _app.TypeNumber(_number);
            var code = _app.Request((context, manager, helper) => manager.GenerateTwoFactorTokenAsync(id, "EmailCode"));

            Assert.AreEqual(SignInStatus.Failure, _app.TypeCode("EmailCode", code));
            Assert.IsNull(_app.Visitor());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_is_only_offered_the_sms_code()
        {
            foreach (var id in new[] { Add(SmsAccount()), Add(SavedSmsAccountWithOtherAddress()) })
            {
                var offered = _app.Request((context, manager, helper) => manager.GetValidTwoFactorProvidersAsync(id));
                CollectionAssert.AreEqual(new[] { "PhoneCode" }, offered.ToArray());
            }
        }

        private ApplicationUser SavedSmsAccountWithOtherAddress()
        {
            var user = SavedSmsAccount();
            user.UserName = user.Email = _number.Last() + "earlier." + _pilotEmail;
            return user;
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Mail_is_sent_to_email_accounts_only()
        {
            var email = Add(EmailAccount());
            var sms = Add(SmsAccount());
            var saved = Add(SavedSmsAccountWithOtherAddress());

            foreach (var id in new[] { sms, saved, email })
                _app.Request(async (context, manager, helper) =>
                {
                    await manager.SendEmailAsync(id, "Reset Password", "Link");
                    return true;
                });

            Assert.AreEqual($"member.{_tag}@example.invalid", string.Join(", ", _app.Mail.Select(m => m.Destination)));
        }

        // ---- The code is never skipped

        private void AssertCodeIsNotSkipped()
        {
            var status = _app.TypeNumber(_number);

            Assert.IsNull(_app.Visitor(), "Signed in without a code");
            Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, status);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_with_two_factor_off_still_needs_the_code()
        {
            var user = SmsAccount();
            user.TwoFactorEnabled = false;
            Add(user);

            AssertCodeIsNotSkipped();

            SignInBySms();
            Assert.IsNotNull(_app.Visitor(), "The code still works");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_without_a_confirmed_number_is_not_signed_in()
        {
            var user = SmsAccount();
            user.PhoneNumber = null;
            user.PhoneNumberConfirmed = false;
            user.EmailConfirmed = false;
            var id = Add(user);

            AssertCodeIsNotSkipped();

            var offered = _app.Request((context, manager, helper) => manager.GetValidTwoFactorProvidersAsync(id));
            Assert.AreEqual(0, offered.Count, "No code can be sent: " + string.Join(", ", offered));
        }

        private void RememberBrowser(string userId)
        {
            _app.Request((context, manager, helper) =>
            {
                // As /Manage/RememberBrowser does
                context.Authentication.SignIn(new AuthenticationProperties { IsPersistent = true },
                    context.Authentication.CreateTwoFactorRememberBrowserIdentity(userId));
                return Task.FromResult(true);
            });
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_needs_the_code_also_in_a_remembered_browser()
        {
            RememberBrowser(Add(SmsAccount()));

            AssertCodeIsNotSkipped();
        }

        // ---- Roles

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_account_has_no_role_when_signed_in()
        {
            Add(SmsAccount(), Roles);

            SignInBySms();

            Assert.AreEqual("", string.Join(", ", VisitorRoles()));
        }

        /// <summary>
        /// A session from before the rule, whose cookie was issued more than 30 minutes ago. The first request renews the cookie;
        /// the renewed one counts from the next request.
        /// </summary>
        private void OpenSession(string userId)
        {
            _app.Request(async (context, manager, helper) =>
            {
                var identity = await manager.CreateIdentityAsync(await manager.FindByIdAsync(userId), DefaultAuthenticationTypes.ApplicationCookie);
                var now = DateTimeOffset.UtcNow;
                context.Authentication.SignIn(new AuthenticationProperties { IssuedUtc = now.AddMinutes(-31), ExpiresUtc = now.AddDays(1) }, identity);
                return true;
            });
            CollectionAssert.AreEqual(Roles, VisitorRoles(), "The request that renews the cookie still has the earlier roles");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Open_session_of_an_sms_account_loses_its_roles_at_the_30_minute_check()
        {
            OpenSession(Add(SmsAccount(), Roles));

            Assert.AreEqual("", string.Join(", ", VisitorRoles()));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Open_session_of_a_saved_sms_account_loses_its_roles_at_the_30_minute_check()
        {
            OpenSession(Add(SavedSmsAccount(), Roles));

            Assert.AreEqual("", string.Join(", ", VisitorRoles()));
        }

        // ---- E-mail accounts are unchanged

        [TestMethod]
        [TestCategory("Integration")]
        public void Open_session_of_an_email_account_keeps_its_roles_at_the_30_minute_check()
        {
            OpenSession(Add(EmailAccount(), Roles));

            CollectionAssert.AreEqual(Roles, VisitorRoles());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Email_account_signs_in_with_password_and_a_code_by_sms()
        {
            var id = Add(EmailAccount(), Roles);

            Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, _app.TypePassword($"member.{_tag}@example.invalid", Password));
            Assert.IsNull(_app.Visitor());
            var offered = _app.Request((context, manager, helper) => manager.GetValidTwoFactorProvidersAsync(id));
            CollectionAssert.AreEquivalent(new[] { "PhoneCode", "EmailCode" }, offered.ToArray());
            Assert.IsTrue(_app.AskForCode("PhoneCode"));
            Assert.AreEqual(_number, _app.Sms.Single().Destination);
            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", SignInApp.CodeIn(_app.Sms.Single())));

            CollectionAssert.AreEqual(Roles, VisitorRoles());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Email_account_signs_in_with_password_and_a_code_by_mail()
        {
            Add(EmailAccount(), Roles);

            Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, _app.TypePassword($"member.{_tag}@example.invalid", Password));
            Assert.IsNull(_app.Visitor());
            Assert.IsTrue(_app.AskForCode("EmailCode"));
            Assert.AreEqual($"member.{_tag}@example.invalid", _app.Mail.Single().Destination);
            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("EmailCode", SignInApp.CodeIn(_app.Mail.Single())));

            CollectionAssert.AreEqual(Roles, VisitorRoles());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Email_account_without_a_second_factor_signs_in_with_the_password()
        {
            Add(EmailAccount(secondFactor: false), Roles);

            Assert.AreEqual(SignInStatus.Success, _app.TypePassword($"member.{_tag}@example.invalid", Password));

            CollectionAssert.AreEqual(Roles, VisitorRoles());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Email_account_skips_the_code_in_a_remembered_browser()
        {
            RememberBrowser(Add(EmailAccount(), Roles));

            Assert.AreEqual(SignInStatus.Success, _app.TypePassword($"member.{_tag}@example.invalid", Password));

            CollectionAssert.AreEqual(Roles, VisitorRoles());
        }
    }
}
