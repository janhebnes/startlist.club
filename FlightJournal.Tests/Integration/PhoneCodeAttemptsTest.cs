using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FakeItEasy;
using FlightJournal.Web.Configuration;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Models;
using FlightJournal.Web.Translations;
using Microsoft.AspNet.Identity;
using Microsoft.Owin;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SignInStatus = FlightJournal.Web.Models.SignInStatus;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// How many times a phone code can be tried and sent. Runs the app's sign-in setup and the pages' controllers against the two
    /// LocalDB development databases, with tagged made-up rows that TestCleanup deletes again. Nothing is sent.
    /// </summary>
    [TestClass]
    public class PhoneCodeAttemptsTest
    {
        private const string Password = "made-up-password-1";
        private const string WrongCode = "The code is not correct. Check it and try again.";
        private const string Wait15Minutes = "Too many wrong codes. Wait 15 minutes, and then request a new code.";
        private const string TryTomorrow = "The phone number cannot be confirmed right now. Try again tomorrow.";
        private const string JustSent = "A code has just been sent. Wait a minute before you request a new one.";
        private const string NotSent = "The code could not be sent right now. Try again later.";
        private const string NewCode = "Too many wrong codes. Request a new code.";
        private const string ExpiredNumber = "The sign-in has expired. Request a new code.";
        private const string ExpiredPassword = "The sign-in has expired. Sign in again.";

        private readonly List<int> _pilotIds = new List<int>();
        private string _tag;
        private string _number;
        private string _otherNumber;
        private int _clubId;
        private int _locationId;
        private SignInApp _app;
        private DateTime _now;
        private AttemptLimiter _limiter;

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

            // Touch Localizations while HttpContext.Current is null: the static constructor then skips .po loading
            HttpContext.Current = null;
            if (!Internationalization.Localizations.ContainsKey("en"))
                Internationalization.Localizations["en"] = new Localization();

            // Never used to send: every request in SignInApp collects its messages
            Settings.ResetTwilioSms(() => TwilioSmsConfig.Resolve("made-up", "made-up", "+4500000000", null, null, null, null));
        }

        [ClassCleanup]
        public static void ClassCleanup()
        {
            Settings.ResetTwilioSms();
        }

        [TestInitialize]
        public void TestInitialize()
        {
            _tag = Guid.NewGuid().ToString("N").Substring(0, 12);
            // No Danish number starts with 0
            var digits = (Math.Abs(Guid.NewGuid().GetHashCode()) % 1000000).ToString("D6");
            _number = "+4500" + digits;
            _otherNumber = "+4501" + digits;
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
                foreach (var number in new[] { _number, _otherNumber })
                {
                    var pilot = db.Pilots.Add(new Pilot { Name = "Test pilot " + _tag, ClubId = _clubId, MobilNumber = number });
                    db.SaveChanges();
                    _pilotIds.Add(pilot.PilotId);
                }
            }
            _app = new SignInApp();
            _now = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            _limiter = new AttemptLimiter(() => _now);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            HttpContext.Current = null;
            var boundTo = _pilotIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
            using (var db = new ApplicationDbContext())
            {
                foreach (var user in db.Users.Where(u => boundTo.Contains(u.BoundToPilotId)).ToList())
                    db.Users.Remove(user);
                db.SaveChanges();
            }
            using (var db = new FlightContext())
            {
                db.Pilots.RemoveRange(db.Pilots.Where(p => _pilotIds.Contains(p.PilotId)));
                db.SaveChanges();
                db.Clubs.RemoveRange(db.Clubs.Where(c => c.ClubId == _clubId));
                db.SaveChanges();
                db.Locations.RemoveRange(db.Locations.Where(l => l.LocationId == _locationId));
                db.SaveChanges();
            }
        }

        private string Email(string name = "member")
        {
            return $"{name}.{_tag}@example.invalid";
        }

        /// <summary>An account with a password. Without a number unless it is given one.</summary>
        private string AddAccount(string name = "member", string number = null, bool lockout = false, string userName = null)
        {
            using (var db = new ApplicationDbContext())
            {
                var user = db.Users.Add(new ApplicationUser
                {
                    UserName = userName ?? Email(name), Email = Email(name), EmailConfirmed = true,
                    PasswordHash = new PasswordHasher().HashPassword(Password), SecurityStamp = Guid.NewGuid().ToString(),
                    PhoneNumber = number, PhoneNumberConfirmed = number != null, TwoFactorEnabled = number != null, LockoutEnabled = lockout,
                    BoundToPilotId = _pilotIds[0].ToString(CultureInfo.InvariantCulture)
                });
                db.SaveChanges();
                return user.Id;
            }
        }

        private static ApplicationUser Stored(string userId)
        {
            using (var db = new ApplicationDbContext())
                return db.Users.Single(u => u.Id == userId);
        }

        private static string OtherThan(string code)
        {
            return code == "123456" ? "654321" : "123456";
        }

        // ---- Signing in by SMS: the count belongs to the sign-in, never to the account or the number

        /// <summary>Types a number, asks for the code, and returns it.</summary>
        private static string StartSignIn(SignInApp app, string number)
        {
            Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, app.TypeNumber(number));
            Assert.IsTrue(app.AskForCode("PhoneCode"));
            Assert.AreEqual(number, app.Sms.Last().Destination);
            return SignInApp.CodeIn(app.Sms.Last());
        }

        private static void UseUp(SignInApp app, string provider, string code)
        {
            for (var i = 1; i < 5; i++)
                Assert.AreEqual(SignInStatus.Failure, app.TypeCode(provider, OtherThan(code)), "wrong code " + i);
            Assert.AreEqual(SignInStatus.NewCodeNeeded, app.TypeCode(provider, OtherThan(code)), "wrong code 5");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Five_wrong_codes_end_the_sign_in_and_a_new_code_works_at_once()
        {
            for (var round = 0; round < 3; round++)
            {
                var code = StartSignIn(_app, _number);
                UseUp(_app, "PhoneCode", code);

                Assert.AreEqual(SignInStatus.NewCodeNeeded, _app.TypeCode("PhoneCode", code), "The right code, too late");
                Assert.IsNull(_app.Visitor());
            }
            using (var db = new ApplicationDbContext())
                Assert.IsFalse(db.Users.Single(u => u.UserName == _number).LockoutEnabled, "Wrong codes never lock the account");

            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", StartSignIn(_app, _number)));
            Assert.AreEqual(_number, _app.Visitor().Identity.GetUserName());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Right_code_works_after_four_wrong_ones()
        {
            var code = StartSignIn(_app, _number);
            for (var i = 0; i < 4; i++)
                Assert.AreEqual(SignInStatus.Failure, _app.TypeCode("PhoneCode", OtherThan(code)));

            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", code));
            Assert.IsNotNull(_app.Visitor());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Two_sign_ins_at_the_same_time_do_not_affect_each_other()
        {
            // The same number on two devices, and another number on a third
            var sameNumber = new SignInApp();
            var other = new SignInApp();
            var code = StartSignIn(_app, _number);
            var codeOnSecond = StartSignIn(sameNumber, _number);
            var codeOnThird = StartSignIn(other, _otherNumber);

            UseUp(_app, "PhoneCode", code);

            Assert.AreEqual(SignInStatus.Success, sameNumber.TypeCode("PhoneCode", codeOnSecond));
            Assert.AreEqual(SignInStatus.Success, other.TypeCode("PhoneCode", codeOnThird));
            Assert.IsNull(_app.Visitor());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Next_person_on_the_same_device_is_not_affected()
        {
            UseUp(_app, "PhoneCode", StartSignIn(_app, _number));

            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", StartSignIn(_app, _otherNumber)));
            Assert.AreEqual(_otherNumber, _app.Visitor().Identity.GetUserName());
        }

        private void AssertRefused(params Claim[] claims)
        {
            var code = StartSignIn(_app, _number);
            string userId;
            using (var db = new ApplicationDbContext())
                userId = db.Users.Single(u => u.UserName == _number).Id;
            _app.Request((context, manager, helper) =>
            {
                var identity = new ClaimsIdentity(DefaultAuthenticationTypes.TwoFactorCookie);
                identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId));
                identity.AddClaims(claims);
                context.Authentication.SignIn(identity);
                return Task.FromResult(true);
            });

            Assert.AreEqual(SignInStatus.Expired, _app.TypeCode("PhoneCode", code));
            Assert.IsNull(_app.Visitor());
            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", StartSignIn(_app, _number)), "A new code works");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sign_in_started_before_the_update_needs_a_new_code()
        {
            AssertRefused();
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sign_in_kept_open_for_more_than_a_day_needs_a_new_code()
        {
            AssertRefused(new Claim(SignInHelper.AttemptClaim, SignInHelper.NewAttempt(DateTime.UtcNow.AddHours(-24).AddMinutes(-1))));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sign_in_is_open_for_longer_than_a_code_works()
        {
            StartSignIn(_app, _number);

            var ticket = _app.Request((context, manager, helper) => context.Authentication.AuthenticateAsync(DefaultAuthenticationTypes.TwoFactorCookie));

            Assert.AreEqual(TimeSpan.FromMinutes(10), ticket.Properties.ExpiresUtc - ticket.Properties.IssuedUtc);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_new_attempts_for_a_code_the_sms_account_can_not_get()
        {
            var code = StartSignIn(_app, _number);
            UseUp(_app, "PhoneCode", code);

            Assert.IsFalse(_app.AskForCode("EmailCode"));

            Assert.AreEqual(SignInStatus.NewCodeNeeded, _app.TypeCode("PhoneCode", code));
            Assert.IsNull(_app.Visitor());
            Assert.AreEqual(0, _app.Mail.Count);
            Assert.AreEqual(1, _app.Sms.Count);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_new_attempts_for_a_code_to_an_unconfirmed_number()
        {
            var id = AddAccount(number: _number);
            using (var db = new ApplicationDbContext())
            {
                db.Users.Single(u => u.Id == id).PhoneNumberConfirmed = false;
                db.SaveChanges();
            }
            _app.TypePassword(Email(), Password);
            Assert.IsTrue(_app.AskForCode("EmailCode"));
            var code = SignInApp.CodeIn(_app.Mail.Single());
            UseUp(_app, "EmailCode", code);

            Assert.IsFalse(_app.AskForCode("PhoneCode"));

            Assert.AreEqual(SignInStatus.NewCodeNeeded, _app.TypeCode("EmailCode", code));
            Assert.IsNull(_app.Visitor());
            Assert.AreEqual(0, _app.Sms.Count);
        }

        // ---- The same limit for the second factor after a password

        [TestMethod]
        [TestCategory("Integration")]
        public void Second_factor_has_the_same_limit_and_a_new_code_works_at_once()
        {
            AddAccount(number: _number);
            foreach (var provider in new[] { "PhoneCode", "EmailCode" })
            {
                var sent = provider == "PhoneCode" ? _app.Sms : _app.Mail;
                Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, _app.TypePassword(Email(), Password));
                Assert.IsTrue(_app.AskForCode(provider));
                var code = SignInApp.CodeIn(sent.Last());
                UseUp(_app, provider, code);
                Assert.AreEqual(SignInStatus.NewCodeNeeded, _app.TypeCode(provider, code), "The right code, too late");

                // From the page for sending a code, without the password again
                Assert.IsTrue(_app.AskForCode(provider));
                Assert.AreEqual(SignInStatus.Success, _app.TypeCode(provider, SignInApp.CodeIn(sent.Last())));
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Existing_lockout_still_applies_to_accounts_that_have_it()
        {
            AddAccount(number: _number, lockout: true);
            _app.TypePassword(Email(), Password);
            _app.AskForCode("PhoneCode");
            var code = SignInApp.CodeIn(_app.Sms.Last());
            for (var i = 0; i < 4; i++)
                Assert.AreEqual(SignInStatus.Failure, _app.TypeCode("PhoneCode", OtherThan(code)));

            Assert.AreEqual(SignInStatus.LockedOut, _app.TypeCode("PhoneCode", OtherThan(code)));
            Assert.AreEqual(SignInStatus.LockedOut, _app.TypeCode("PhoneCode", code));
        }

        // ---- The pages for signing in

        /// <summary>One request to a page. The controller sees the same request as the sign-in setup.</summary>
        private TResult Open<TResult>(Func<IOwinContext, ApplicationUserManager, Controller> create, Func<Controller, Task<TResult>> action, bool smsFails = false)
        {
            return _app.Request(async (context, manager, helper) =>
            {
                if (smsFails)
                    manager.SmsService = new FailingSms();
                var http = A.Fake<HttpContextBase>();
                A.CallTo(() => http.Items).Returns(new Hashtable { ["owin.Environment"] = context.Environment });
                A.CallTo(() => http.User).ReturnsLazily(() => context.Authentication.User);
                // Read by the list of demo accounts
                HttpContext.Current = new HttpContext(new HttpRequest("", "http://localhost/", ""), new HttpResponse(new StringWriter()));
                HttpContext.Current.Items["owin.Environment"] = context.Environment;
                var controller = create(context, manager);
                controller.ControllerContext = new ControllerContext(http, new RouteData(), controller);
                controller.Url = new UrlHelper(new RequestContext(http, new RouteData()));
                return await action(controller);
            });
        }

        private sealed class FailingSms : IIdentityMessageService
        {
            public Task SendAsync(IdentityMessage message)
            {
                throw new SmsDeliveryException(null, null, TwilioSmsMode.LegacyUs1AuthToken, null);
            }
        }

        private static string Errors(ActionResult result, string field = "")
        {
            var state = ((ViewResult)result).ViewData.ModelState;
            return string.Join(" ", state[field]?.Errors.Select(e => e.ErrorMessage) ?? new string[0]);
        }

        private ActionResult PostSms(LoginViewModel model, bool smsFails = false)
        {
            return Open((context, manager) => new AccountController(manager), c => ((AccountController)c).TokenLogin(model, null), smsFails);
        }

        private LoginViewModel PostNumber(string number)
        {
            var model = (LoginViewModel)((ViewResult)PostSms(new LoginViewModel { MobilNumber = number })).Model;
            Assert.IsTrue(model.MobilNumberValidated, "The form for the code is shown");
            return model;
        }

        private ActionResult PostCode(string number, string code)
        {
            return PostSms(new LoginViewModel { MobilNumber = number, MobilNumberValidated = true, VerifyCode = code });
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_page_shows_the_number_again_after_five_wrong_codes()
        {
            PostNumber(_number);
            var code = SignInApp.CodeIn(_app.Sms.Single());
            for (var i = 0; i < 4; i++)
            {
                var wrong = PostCode(_number, OtherThan(code));
                Assert.AreEqual(WrongCode, Errors(wrong, "VerifyCode"));
                Assert.IsTrue(((LoginViewModel)((ViewResult)wrong).Model).MobilNumberValidated);
            }

            foreach (var late in new[] { OtherThan(code), code })
            {
                var ended = PostCode(_number, late);
                Assert.AreEqual(NewCode, Errors(ended, "MobilNumber"));
                Assert.IsFalse(((LoginViewModel)((ViewResult)ended).Model).MobilNumberValidated, "The form for the number is shown");
            }

            PostNumber(_number);
            Assert.AreEqual(2, _app.Sms.Count);
            Assert.IsInstanceOfType(PostCode(_number, SignInApp.CodeIn(_app.Sms.Last())), typeof(RedirectToRouteResult));
            Assert.AreEqual(_number, _app.Visitor().Identity.GetUserName());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Sms_page_shows_the_number_again_when_the_sign_in_has_expired()
        {
            PostNumber(_number);
            var code = SignInApp.CodeIn(_app.Sms.Single());
            _app = new SignInApp();   // the cookie is gone

            var expired = PostCode(_number, code);

            Assert.AreEqual(ExpiredNumber, Errors(expired, "MobilNumber"));
            Assert.IsFalse(((LoginViewModel)((ViewResult)expired).Model).MobilNumberValidated, "The form for the number is shown");
            PostNumber(_number);
            Assert.IsInstanceOfType(PostCode(_number, SignInApp.CodeIn(_app.Sms.Single())), typeof(RedirectToRouteResult));
            Assert.IsNotNull(_app.Visitor());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Second_factor_page_goes_back_to_the_sign_in_when_it_has_expired()
        {
            var expired = (ViewResult)Open((context, manager) => new AccountController(manager),
                c => ((AccountController)c).VerifyCode(new VerifyCodeViewModel { Provider = "PhoneCode", Code = "123456", ReturnUrl = "/Flight" }));

            Assert.AreEqual("Login", expired.ViewName);
            Assert.AreEqual(ExpiredPassword, Errors(expired));
            Assert.AreEqual(LoginViewModel.State.Login, ((LoginViewModel)expired.Model).LoginState);
            Assert.AreEqual("/Flight", expired.ViewBag.ReturnUrl);

            AddAccount(number: _number);
            Assert.AreEqual(SignInStatus.RequiresTwoFactorAuthentication, _app.TypePassword(Email(), Password));
            Assert.IsTrue(_app.AskForCode("PhoneCode"));
            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", SignInApp.CodeIn(_app.Sms.Single())));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_attempts_are_given_when_the_code_was_not_sent()
        {
            var code = StartSignIn(_app, _number);
            _app = new SignInApp();

            var result = PostSms(new LoginViewModel { MobilNumber = _number }, smsFails: true);

            Assert.IsFalse(((LoginViewModel)((ViewResult)result).Model).MobilNumberValidated);
            Assert.AreNotEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", code));
            Assert.IsNull(_app.Visitor());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Second_factor_page_goes_back_to_sending_after_five_wrong_codes()
        {
            AddAccount(number: _number);
            _app.TypePassword(Email(), Password);
            _app.AskForCode("PhoneCode");
            var wrong = OtherThan(SignInApp.CodeIn(_app.Sms.Single()));
            Func<ActionResult> post = () => Open((context, manager) => new AccountController(manager),
                c => ((AccountController)c).VerifyCode(new VerifyCodeViewModel { Provider = "PhoneCode", Code = wrong, ReturnUrl = "/Flight" }));

            for (var i = 0; i < 4; i++)
                Assert.AreEqual(WrongCode, Errors(post()));
            var ended = (ViewResult)post();

            Assert.AreEqual("SendCode", ended.ViewName);
            Assert.AreEqual(NewCode, Errors(ended));
            var model = (SendCodeViewModel)ended.Model;
            Assert.AreEqual("/Flight", model.ReturnUrl);
            CollectionAssert.AreEquivalent(new[] { "PhoneCode", "EmailCode" }, model.Providers.Select(p => p.Value).ToArray());
        }

        // ---- Confirming a phone number

        private void SignIn(string userId)
        {
            _app = new SignInApp();
            _app.Request(async (context, manager, helper) =>
            {
                await helper.SignInAsync(await manager.FindByIdAsync(userId), false, false);
                return true;
            });
        }

        private ActionResult Confirm(string number, string code)
        {
            return Open((context, manager) => new ManageController(manager, _limiter),
                c => ((ManageController)c).VerifyPhoneNumber(new VerifyPhoneNumberViewModel { PhoneNumber = number, Code = code }));
        }

        private ActionResult Send(string number, bool smsFails = false)
        {
            return Open((context, manager) => new ManageController(manager, _limiter),
                c => ((ManageController)c).AddPhoneNumber(new AddPhoneNumberViewModel { Number = number }), smsFails);
        }

        private string RightCode(string userId, string number)
        {
            return _app.Request((context, manager, helper) => manager.GenerateChangePhoneNumberTokenAsync(userId, number));
        }

        private static void AssertRedirect(ManageController.ManageMessageId expected, ActionResult result)
        {
            Assert.IsInstanceOfType(result, typeof(RedirectToRouteResult), result is ViewResult ? Errors(result) : "");
            Assert.AreEqual(expected, ((RedirectToRouteResult)result).RouteValues["Message"]);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Library_binds_the_code_to_the_number_and_counts_nothing()
        {
            var id = AddAccount(number: _otherNumber);
            var before = Stored(id);
            var code = RightCode(id, _number);
            Func<string, string, bool> confirm = (number, typed) => _app.Request(
                async (context, manager, helper) => (await manager.ChangePhoneNumberAsync(id, number, typed)).Succeeded);

            for (var i = 0; i < 10; i++)
                Assert.IsFalse(confirm(_number, OtherThan(code)));
            Assert.IsFalse(confirm(_otherNumber, code), "another number");
            Assert.IsFalse(confirm("00" + _number.Substring(1), code), "the same number written differently");

            var after = Stored(id);
            Assert.AreEqual(before.SecurityStamp, after.SecurityStamp);
            Assert.AreEqual(before.PhoneNumber, after.PhoneNumber);
            Assert.AreEqual(before.AccessFailedCount, after.AccessFailedCount);
            Assert.IsNull(after.LockoutEndDateUtc);

            Assert.IsTrue(confirm(_number, code), "The right code isn't used up by wrong ones");
            Assert.AreEqual(_number, Stored(id).PhoneNumber);
            Assert.AreNotEqual(before.SecurityStamp, Stored(id).SecurityStamp);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Confirming_pauses_for_15_minutes_after_five_wrong_codes()
        {
            var id = AddAccount();
            SignIn(id);
            var code = RightCode(id, _number);
            for (var i = 0; i < 4; i++)
                Assert.AreEqual(WrongCode, Errors(Confirm(_number, OtherThan(code))));

            Assert.AreEqual(Wait15Minutes, Errors(Confirm(_number, OtherThan(code))));
            Assert.AreEqual(Wait15Minutes, Errors(Confirm(_number, code)), "The right code, in the pause");
            Assert.AreEqual(Wait15Minutes, Errors(Send(_number)), "No new code in the pause");
            Assert.AreEqual(0, _app.Sms.Count);
            Assert.IsNull(Stored(id).PhoneNumber);

            _now += TimeSpan.FromMinutes(15);
            AssertRedirect(ManageController.ManageMessageId.AddPhoneSuccess, Confirm(_number, code));
            Assert.AreEqual(_number, Stored(id).PhoneNumber);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Right_code_confirms_the_number_after_four_wrong_ones()
        {
            var id = AddAccount();
            SignIn(id);
            var code = RightCode(id, _number);
            for (var i = 0; i < 4; i++)
                Confirm(_number, OtherThan(code));

            AssertRedirect(ManageController.ManageMessageId.AddPhoneSuccess, Confirm("00" + _number.Substring(1).Insert(2, " "), code));
            Assert.AreEqual(_number, Stored(id).PhoneNumber, "Stored in one form");
            Assert.IsTrue(Stored(id).PhoneNumberConfirmed);

            // The four wrong ones still count
            Assert.AreEqual(Wait15Minutes, Errors(Confirm(_otherNumber, "000000")));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Accounts_share_the_count_for_a_number_however_it_is_written()
        {
            var written = new[] { _number, "00" + _number.Substring(1), _number.Insert(3, " "), " " + _number, "0045 " + _number.Substring(3) };
            foreach (var name in new[] { "first", "second" })
            {
                var id = AddAccount(name);
                SignIn(id);
                var wrong = OtherThan(RightCode(id, _number));
                foreach (var number in written)
                    Confirm(number, wrong);
            }

            var third = AddAccount("third");
            SignIn(third);
            Assert.AreEqual(TryTomorrow, Errors(Confirm(_number, RightCode(third, _number))));
            Assert.AreEqual(TryTomorrow, Errors(Send(_number)));
            Assert.AreEqual(0, _app.Sms.Count);
            Assert.IsNull(Stored(third).PhoneNumber);

            AssertRedirect(ManageController.ManageMessageId.AddPhoneSuccess, Confirm(_otherNumber, RightCode(third, _otherNumber)));
        }

        // ---- Sending the code for confirming a phone number

        [TestMethod]
        [TestCategory("Integration")]
        public void Code_is_sent_to_the_number_in_one_form_and_confirms_it()
        {
            var id = AddAccount();
            SignIn(id);
            // Eight digits get the default country code
            foreach (var written in new[] { _number.Substring(3), "0045 " + _number.Substring(3), _number })
            {
                var result = (RedirectToRouteResult)Send(written);
                Assert.AreEqual("VerifyPhoneNumber", result.RouteValues["action"]);
                Assert.AreEqual(_number, result.RouteValues["PhoneNumber"]);
                Assert.AreEqual(_number, _app.Sms.Last().Destination);
                _now += TimeSpan.FromMinutes(1);
            }

            AssertRedirect(ManageController.ManageMessageId.AddPhoneSuccess, Confirm(_number, SignInApp.CodeIn(_app.Sms.Last())));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Codes_are_sent_once_a_minute_and_five_times_a_day()
        {
            SignIn(AddAccount());
            Send(_number);
            Assert.AreEqual(JustSent, Errors(Send("00" + _number.Substring(1))));
            Assert.AreEqual(1, _app.Sms.Count);
            Assert.IsInstanceOfType(Send(_otherNumber), typeof(RedirectToRouteResult), "Another number can be tried at once");

            for (var i = 0; i < 3; i++)
            {
                _now += TimeSpan.FromMinutes(1);
                Assert.IsInstanceOfType(Send(_number), typeof(RedirectToRouteResult));
            }
            _now += TimeSpan.FromMinutes(1);
            Assert.AreEqual(TryTomorrow, Errors(Send(_number)));
            Assert.AreEqual(5, _app.Sms.Count);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Limit_for_the_whole_site_stops_confirming_but_not_signing_in()
        {
            for (var i = 0; i < 50; i++)
                Assert.IsNotNull(_limiter.TryBegin(out _, PhoneCodeLimits.SentOnSiteDay.For("")));
            SignIn(AddAccount());

            Assert.AreEqual(TryTomorrow, Errors(Send(_number)));
            Assert.AreEqual(0, _app.Sms.Count);

            _app = new SignInApp();
            Assert.AreEqual(SignInStatus.Success, _app.TypeCode("PhoneCode", StartSignIn(_app, _number)));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Failed_sms_shows_a_message()
        {
            SignIn(AddAccount());

            Assert.AreEqual(NotSent, Errors(Send(_number, smsFails: true)));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Number_without_a_country_code_is_refused()
        {
            SignIn(AddAccount());

            Assert.AreNotEqual("", Errors(Send("123456789"), "Number"));
            Assert.AreEqual(0, _app.Sms.Count);
            Assert.AreEqual("Error", ((ViewResult)Confirm("123456789", "123456")).ViewName);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Account_that_signs_in_with_its_number_is_sent_no_code_for_another()
        {
            AssertSentNoCodeForAnotherNumber(AddAccount(number: _number, userName: _number));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Saved_sms_account_is_sent_no_code_for_another_number()
        {
            var id = AddAccount(number: _number);
            using (var db = new ApplicationDbContext())
            {
                // As saved in the user administration: the last digit of the number and an address, and no password
                var user = db.Users.Single(u => u.Id == id);
                user.UserName = user.Email = _number.Last() + Email();
                user.PasswordHash = null;
                db.SaveChanges();
            }
            AssertSentNoCodeForAnotherNumber(id);
        }

        private void AssertSentNoCodeForAnotherNumber(string id)
        {
            SignIn(id);

            AssertRedirect(ManageController.ManageMessageId.Error, Send(_otherNumber));
            for (var i = 0; i < 6; i++)
                AssertRedirect(ManageController.ManageMessageId.Error, Confirm(_otherNumber, "123456"));

            Assert.AreEqual(0, _app.Sms.Count);
            Assert.IsNull(_limiter.Blocking(PhoneCodeLimits.WrongCode(id, _otherNumber)), "Nothing is counted");
            Assert.AreEqual(_number, Stored(id).PhoneNumber);
        }
    }
}
