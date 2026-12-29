using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Data.Common;
using System.Data.Entity.Infrastructure.Interception;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Mvc;
using System.Web.Script.Serialization;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Extensions;
using FlightJournal.Web.Models;
using FlightJournal.Web.Translations;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SignInStatus = FlightJournal.Web.Models.SignInStatus;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// An administrator chooses the pilot when creating or editing a user. Posts to the real pages with the real user manager,
    /// against the two LocalDB development databases, with tagged made-up rows that TestCleanup deletes again. Nothing is sent.
    /// </summary>
    [TestClass]
    public class ChoosePilotTest
    {
        private const string Password = "made-up-password-1";
        private const string NotFromList = "Choose a pilot from the list, or clear the field.";
        private const string NotActive = "The pilot can't be chosen, because the membership has ended or the pilot was deleted.";
        private const string AddressTaken = "An account with this address already exists.";
        private const string LinkChanged = "The link has been changed since you opened the page. Check it and save again.";
        private static readonly string[] Roles = { "Editor", "Manager", "Administrator" };

        private readonly List<int> _clubIds = new List<int>();
        private string _tag;
        private string _name;
        private string _number;
        private int _locationId;
        private int _pilotId;
        private SignInApp _admin;

        private string Club => "T" + _tag;
        private string OtherClub => "U" + _tag;
        private string PilotEmail => $"member.{_tag}@example.invalid";
        private string OwnEmail => $"own.{_tag}@example.invalid";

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
            _name = "N" + Guid.NewGuid().ToString("N").Substring(0, 12);
            _number = "+4500" + (Math.Abs(Guid.NewGuid().GetHashCode()) % 1000000).ToString("D6");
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
            _pilotId = AddPilot("Søren Ærø-Åby " + _name, PilotEmail, member: "4711");
            _admin = new SignInApp();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            using (var db = new ApplicationDbContext())
            {
                foreach (var user in db.Users.Where(u => u.Email.Contains(_tag) || u.UserName.Contains(_tag) || u.UserName == _number).ToList())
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

        private int AddPilot(string name, string email = null, bool otherClub = false, DateTime? exit = null, string member = null)
        {
            using (var db = new FlightContext())
            {
                var pilot = db.Pilots.Add(new Pilot
                {
                    Name = name, ClubId = _clubIds[otherClub ? 1 : 0], Email = email, MobilNumber = "+4500000199", ExitDate = exit, MemberId = member
                });
                db.SaveChanges();
                return pilot.PilotId;
            }
        }

        private int FormerPilot() => AddPilot("Former " + _name, exit: DateTime.Now.AddDays(-1));

        private int DeletedPilot()
        {
            var id = AddPilot("Deleted " + _name);
            using (var db = new FlightContext())
            {
                db.Pilots.Remove(db.Pilots.Find(id));
                db.SaveChanges();
            }
            return id;
        }

        private static string Text(int id) => id.ToString(CultureInfo.InvariantCulture);

        private string AddAccount(int? pilot, params string[] roles)
        {
            return Add(new ApplicationUser { UserName = OwnEmail, Email = OwnEmail, EmailConfirmed = true, PasswordHash = new PasswordHasher().HashPassword(Password) }, pilot, roles);
        }

        private string AddSmsAccount(int? pilot, params string[] roles)
        {
            return Add(new ApplicationUser
            {
                UserName = _number, Email = _number.TrimStart('+') + "@sms.invalid", EmailConfirmed = true,
                PhoneNumber = _number, PhoneNumberConfirmed = true, TwoFactorEnabled = true
            }, pilot, roles);
        }

        private static string Add(ApplicationUser user, int? pilot, params string[] roles)
        {
            user.SecurityStamp = Guid.NewGuid().ToString();
            user.BoundToPilotId = pilot.HasValue ? Text(pilot.Value) : null;
            using (var db = new ApplicationDbContext())
            {
                foreach (var name in roles)
                    user.Roles.Add(new IdentityUserRole { UserId = user.Id, RoleId = db.Roles.Single(r => r.Name == name).Id });
                db.Users.Add(user);
                db.SaveChanges();
            }
            return user.Id;
        }

        private static ApplicationUser Account(string id)
        {
            using (var db = new ApplicationDbContext())
                return db.Users.Single(u => u.Id == id);
        }

        private static ApplicationUser AccountWithAddress(string email)
        {
            using (var db = new ApplicationDbContext())
                return db.Users.SingleOrDefault(u => u.Email == email || u.UserName == email);
        }

        private static string RolesOf(string id)
        {
            using (var db = new ApplicationDbContext())
            {
                var ids = db.Users.Single(u => u.Id == id).Roles.Select(r => r.RoleId).ToList();
                return string.Join(",", db.Roles.Where(r => ids.Contains(r.Id)).Select(r => r.Name).ToList().OrderBy(n => n));
            }
        }

        /// <summary>Everything about the account that the pages can change.</summary>
        private static string Stored(string id)
        {
            var user = Account(id);
            return $"{user.UserName} {user.Email} {user.EmailConfirmed} {user.SecurityStamp} {user.PasswordHash} link={user.BoundToPilotId} [{RolesOf(id)}]";
        }

        private ActionResult Create(string email, string pilotId, string[] roles = null, string password = Password, string search = null)
        {
            var form = new NameValueCollection { { "Email", email }, { "Password", password }, { "ConfirmPassword", password }, { "PilotId", pilotId }, { "PilotSearch", search } };
            foreach (var role in roles ?? new string[0])
                form.Add("SelectedRole", role);
            return _admin.Post<UsersAdminController>("Create", form);
        }

        private string Created(ActionResult result)
        {
            var redirect = result as RedirectToRouteResult;
            Assert.IsNotNull(redirect, Errors(result));
            Assert.AreEqual("Edit", redirect.RouteValues["action"]);
            return (string)redirect.RouteValues["id"];
        }

        /// <summary>The Edit page's form.</summary>
        private ActionResult Save(string id, int? opened, string chosen, string[] roles = null, string email = null, bool mark = true, string search = null)
        {
            var form = new NameValueCollection
            {
                { "Id", id }, { "Email", email ?? OwnEmail }, { "EmailConfirmed", mark ? "true" : "false" },
                { "LinkedPilotId", opened.HasValue ? Text(opened.Value) : "" }, { "PilotId", chosen }, { "PilotSearch", search }
            };
            foreach (var role in roles ?? new string[0])
                form.Add("SelectedRole", role);
            return _admin.Post<UsersAdminController>("Edit", form);
        }

        private ViewResult EditPage(string id)
        {
            return (ViewResult)_admin.Get<UsersAdminController>("Edit", new NameValueCollection { { "id", id } });
        }

        private static string Errors(ActionResult result)
        {
            var view = result as ViewResult;
            return view == null ? "" : string.Join(" ", view.ViewData.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        }

        private static void AssertSaved(ActionResult result)
        {
            Assert.IsInstanceOfType(result, typeof(RedirectToRouteResult), Errors(result));
        }

        /// <summary>The page comes back with its content and the reason, and nothing was saved.</summary>
        private static ViewResult AssertEditRefused(string reason, string id, Func<ActionResult> save)
        {
            var before = Stored(id);

            var result = save();

            Assert.AreEqual(before, Stored(id), "Nothing changed");
            Assert.IsInstanceOfType(result, typeof(ViewResult));
            Assert.AreEqual(reason, Errors(result));
            AssertRoleList((ViewResult)result);
            return (ViewResult)result;
        }

        private static void AssertRoleList(ViewResult page, params string[] ticked)
        {
            var roles = (page.ViewData.Eval("RolesList") as IEnumerable<SelectListItem>)?.ToList();
            Assert.IsNotNull(roles, "The page has its content");
            CollectionAssert.AreEquivalent(Roles, roles.Select(r => r.Value).ToArray());
            foreach (var role in ticked)
                Assert.IsTrue(roles.Single(r => r.Value == role).Selected, role);
        }

        /// <summary>No account, and the page has everything but the password.</summary>
        private ViewResult AssertNotCreated(string email, ActionResult result, string reason, int? pilot)
        {
            Assert.IsNull(AccountWithAddress(email), "No account");
            var page = result as ViewResult;
            Assert.IsNotNull(page);
            Assert.AreEqual(true, page.ViewData.Eval("NotSaved"));
            if (reason != null)
                Assert.AreEqual(reason, Errors(page));
            Assert.AreNotEqual("", Errors(page));
            Assert.AreEqual(email, page.ViewData.Eval("Email"));
            AssertRoleList(page, "Manager");
            Assert.AreEqual(pilot, page.ViewData.Eval("Pilot.Chosen.Id"));
            return page;
        }

        private static string Json(ActionResult result)
        {
            Assert.IsInstanceOfType(result, typeof(JsonResult));
            return new JavaScriptSerializer().Serialize(((JsonResult)result).Data);
        }

        private static Dictionary<string, object> Read(string json)
        {
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        }

        private string FindJson(string text) => Json(_admin.Post<UsersAdminController>("FindPilots", new NameValueCollection { { "term", text } }));

        private Dictionary<string, object>[] Find(string text)
        {
            return ((System.Collections.IEnumerable)Read(FindJson(text))["pilots"]).Cast<Dictionary<string, object>>().ToArray();
        }

        private Dictionary<string, object> ChosenPilot(int id)
        {
            return Read(Json(_admin.Post<UsersAdminController>("PilotForUser", new NameValueCollection { { "pilotId", Text(id) } })));
        }

        private static void AssertRoleWorks(SignInApp person, string role, string club)
        {
            Assert.IsTrue(person.OnClubPage(club, u => u.IsEditor()), role + " in " + club);
            Assert.AreEqual(role == "Manager", person.OnClubPage(club, u => u.IsManager()), role + " in " + club);
        }

        private static void AssertNoRole(SignInApp person, string club)
        {
            Assert.IsFalse(person.OnClubPage(club, u => u.IsEditor() || u.IsManager()), club);
        }

        private SignInApp SignedIn(string email)
        {
            var person = new SignInApp();
            Assert.AreEqual(SignInStatus.Success, person.TypePassword(email, Password));
            return person;
        }

        // ---- The whole way: find the pilot, password, role, save, sign in

        private void ChoosePilotCreateAndSignIn(string role, bool ownAddress)
        {
            var found = Find(_name).Single();
            var pilot = ChosenPilot((int)found["id"]);
            Assert.AreEqual(PilotEmail, pilot["email"]);
            var email = ownAddress ? OwnEmail : (string)pilot["email"];

            var id = Created(Create(email, found["id"].ToString(), new[] { role }));

            // Edit shows what was stored
            var page = EditPage(id);
            Assert.AreEqual(_pilotId, page.ViewData.Eval("Pilot.Linked.Id"));
            Assert.AreEqual(Club, page.ViewData.Eval("Pilot.Linked.Club"));
            Assert.AreEqual(ownAddress, page.ViewData.Eval("Pilot.AddressDiffers"), "Warning");
            CollectionAssert.AreEqual(new[] { role }, ((IEnumerable<string>)page.ViewData.Eval("WorkingRoles")).ToArray());
            Assert.IsTrue(Account(id).EmailConfirmed);

            // Settings is never opened
            var person = SignedIn(email);
            AssertRoleWorks(person, role, Club);
            AssertNoRole(person, OtherClub);
            Assert.AreEqual(0, _admin.Mail.Count + person.Mail.Count + _admin.Sms.Count + person.Sms.Count, "Nothing is sent");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_manager_can_work_from_the_first_sign_in()
        {
            ChoosePilotCreateAndSignIn("Manager", false);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_editor_can_work_from_the_first_sign_in()
        {
            ChoosePilotCreateAndSignIn("Editor", false);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Different_address_gives_a_warning_and_is_saved()
        {
            ChoosePilotCreateAndSignIn("Manager", true);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_is_never_changed()
        {
            var withoutAddress = AddPilot("Empty " + _name);

            Created(Create(OwnEmail, Text(withoutAddress)));

            using (var db = new FlightContext())
                Assert.IsNull(db.Pilots.Find(withoutAddress).Email);
        }

        // ---- Create: nothing half saved

        [TestMethod]
        [TestCategory("Integration")]
        public void No_account_when_the_role_can_not_be_written()
        {
            var refuse = new RefuseRoleRow();
            DbInterception.Add(refuse);
            ActionResult result;
            try
            {
                result = Create(OwnEmail, Text(_pilotId), new[] { "Manager" });
            }
            finally
            {
                DbInterception.Remove(refuse);
            }

            Assert.AreEqual(1, refuse.Count, "The database was asked");
            AssertNotCreated(OwnEmail, result, null, _pilotId);

            // The same form works afterwards
            Created(Create(OwnEmail, Text(_pilotId), new[] { "Manager" }));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_account_with_a_short_password()
        {
            AssertNotCreated(OwnEmail, Create(OwnEmail, Text(_pilotId), new[] { "Manager" }, password: "abc"), null, _pilotId);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_account_with_a_taken_address()
        {
            var id = AddAccount(null);
            var before = Stored(id);

            var page = Create(OwnEmail, Text(_pilotId), new[] { "Manager" }) as ViewResult;

            Assert.AreEqual(AddressTaken, Errors(page));
            Assert.AreEqual(id, page.ViewData.Eval("ExistingAccountId"), "Link to the account");
            Assert.AreEqual(true, page.ViewData.Eval("NotSaved"));
            Assert.AreEqual(_pilotId, page.ViewData.Eval("Pilot.Chosen.Id"));
            AssertRoleList(page, "Manager");
            Assert.AreEqual(before, Stored(id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_account_with_an_invalid_address()
        {
            Assert.IsInstanceOfType(Create("not an address " + _tag, Text(_pilotId), new[] { "Manager" }), typeof(ViewResult));
            using (var db = new ApplicationDbContext())
                Assert.IsFalse(db.Users.Any(u => u.Email.Contains(_tag)));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_account_with_a_pilot_that_can_not_be_chosen()
        {
            foreach (var pilot in new[] { Text(FormerPilot()), Text(DeletedPilot()), "0", "-1", "abc", "99999999999" })
                AssertNotCreated(OwnEmail, Create(OwnEmail, pilot, new[] { "Manager" }), NotActive, null);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void No_account_with_a_name_that_was_not_chosen_from_the_list()
        {
            foreach (var typed in new[] { "Søren", "<b>Søren" })
            {
                var page = AssertNotCreated(OwnEmail, Create(OwnEmail, "", new[] { "Manager" }, search: typed), NotFromList, null);
                Assert.AreEqual(typed, page.ViewData.Eval("Pilot.SearchText"));
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void New_account_gets_a_role_only_when_the_rule_allows_it()
        {
            foreach (var user in new[]
            {
                new ApplicationUser { UserName = OwnEmail, Email = OwnEmail },
                new ApplicationUser { UserName = _tag, Email = _tag + "@sms.invalid", EmailConfirmed = true }
            })
            {
                Assert.IsFalse(_admin.Request((c, manager, h) => manager.CreateWithRolesAsync(user, Password, new[] { "Manager" })).Succeeded);
                Assert.IsNull(AccountWithAddress(user.Email));
                Assert.AreEqual(0, user.Roles.Count);
            }
        }

        // ---- Create: saved

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_is_optional()
        {
            var id = Created(Create(OwnEmail, null));
            Assert.IsNull(Account(id).BoundToPilotId);
            Assert.AreEqual("", RolesOf(id));

            id = Created(Create(PilotEmail, "", new[] { "Editor", "Manager" }));
            Assert.IsNull(Account(id).BoundToPilotId);
            Assert.AreEqual("Editor,Manager", RolesOf(id));
            Assert.AreEqual(0, ((IEnumerable<string>)EditPage(id).ViewData.Eval("WorkingRoles")).Count());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Unknown_role_is_ignored()
        {
            var id = Created(Create(OwnEmail, Text(_pilotId), new[] { "Editor", "Owner" }));

            Assert.AreEqual("Editor", RolesOf(id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_with_an_account_can_be_chosen_and_the_account_is_shown()
        {
            var sms = AddSmsAccount(_pilotId);
            var first = Created(Create(OwnEmail, Text(_pilotId)));

            var accounts = ((System.Collections.IEnumerable)ChosenPilot(_pilotId)["accounts"]).Cast<Dictionary<string, object>>().ToList();
            CollectionAssert.AreEquivalent(new[] { sms, first }, accounts.Select(a => a["id"]).ToArray());
            Assert.AreEqual(true, accounts.Single(a => (string)a["id"] == sms)["signsInBySms"]);
            Assert.AreEqual(false, accounts.Single(a => (string)a["id"] == first)["signsInBySms"]);
            Assert.AreEqual(OwnEmail, accounts.Single(a => (string)a["id"] == first)["userName"]);

            var second = Created(Create(PilotEmail, Text(_pilotId)));
            Assert.AreEqual(Text(_pilotId), Account(second).BoundToPilotId);

            // Edit shows the others, not the account itself
            var others = ((IEnumerable<object>)EditPage(second).ViewData.Eval("Pilot.Linked.Accounts")).Select(a => new ViewDataDictionary(a).Eval("Id")).ToArray();
            CollectionAssert.AreEquivalent(new[] { sms, first }, others);
        }

        // ---- Public registration

        [TestMethod]
        [TestCategory("Integration")]
        public void Public_registration_ignores_a_posted_pilot_and_role()
        {
            new SignInApp().Post<AccountController>("Register", new NameValueCollection
            {
                { "Email", OwnEmail }, { "Password", Password }, { "ConfirmPassword", Password },
                { "PilotId", Text(_pilotId) }, { "BoundToPilotId", Text(_pilotId) }, { "SelectedRole", "Manager" }, { "EmailConfirmed", "true" }
            });

            var user = AccountWithAddress(OwnEmail);
            Assert.IsNotNull(user);
            Assert.IsNull(user.BoundToPilotId);
            Assert.IsFalse(user.EmailConfirmed);
            Assert.AreEqual("", RolesOf(user.Id));
        }

        // ---- Search

        [TestMethod]
        [TestCategory("Integration")]
        public void Search_shows_active_pilots_with_member_number_and_club()
        {
            var other = AddPilot("Aksel " + _name, otherClub: true, exit: DateTime.Now.AddDays(1));
            FormerPilot();
            DeletedPilot();
            AddPilot("Leaves today " + _name, exit: DateTime.Today);

            var found = Find(_name);

            // Sorted by name
            CollectionAssert.AreEqual(new object[] { other, _pilotId }, found.Select(p => p["id"]).ToArray());
            Assert.AreEqual("Søren Ærø-Åby " + _name + " (4711)", found[1]["name"]);
            CollectionAssert.AreEqual(new object[] { OtherClub, Club }, found.Select(p => p["club"]).ToArray());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Every_word_must_be_in_the_name_or_the_club()
        {
            var other = AddPilot("Søren Ærø-Åby " + _name, otherClub: true);

            Assert.AreEqual(2, Find("søren " + _name).Length);
            Assert.AreEqual(2, Find("  " + _name + "   ærø ").Length);
            Assert.AreEqual(2, Find("Åby " + _name).Length);
            Assert.AreEqual(other, Find(_name + " " + OtherClub).Single()["id"]);
            Assert.AreEqual(0, Find(_name + " nobody").Length);
            Assert.AreEqual(0, Find(_name + " %").Length, "Not a wildcard");
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Search_needs_two_characters()
        {
            foreach (var text in new[] { null, "", " ", "S", " S " })
                Assert.AreEqual(0, Find(text).Length, text);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Search_gives_at_most_twenty_and_says_when_there_are_more()
        {
            for (var i = 0; i < 19; i++)
                AddPilot("Many " + _name);
            Assert.AreEqual(20, Find(_name).Length);
            Assert.AreEqual(false, Read(FindJson(_name))["more"]);

            AddPilot("Many " + _name);

            Assert.AreEqual(20, Find(_name).Length);
            Assert.AreEqual(true, Read(FindJson(_name))["more"]);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Search_result_has_no_contact_details()
        {
            var json = FindJson(_name);

            Assert.IsFalse(json.Contains("@"), json);
            Assert.IsFalse(json.Contains("4500000199"), json);
            CollectionAssert.AreEquivalent(new[] { "id", "name", "club" }, Find(_name).Single().Keys.ToArray());
            CollectionAssert.AreEquivalent(new[] { "id", "name", "club", "email", "accounts" }, ChosenPilot(_pilotId).Keys.ToArray());
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Typed_name_is_not_logged_and_not_in_the_sql_text()
        {
            var sql = new SqlCommandCounter();
            var log = new Log();
            DbInterception.Add(sql);
            Trace.Listeners.Add(log);
            try
            {
                Assert.AreEqual(1, Find(_name).Length);
            }
            finally
            {
                Trace.Listeners.Remove(log);
                DbInterception.Remove(sql);
            }

            Assert.AreNotEqual(0, sql.Count);
            Assert.IsFalse(sql.Commands.Any(c => c.Contains(_name)), "SQL text is sent as telemetry");
            Assert.IsFalse(log.Text.Contains(_name));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Details_are_only_given_for_pilots_that_can_be_chosen()
        {
            foreach (var id in new[] { FormerPilot(), DeletedPilot(), 0 })
                Assert.IsInstanceOfType(_admin.Post<UsersAdminController>("PilotForUser", new NameValueCollection { { "pilotId", Text(id) } }), typeof(HttpNotFoundResult));
        }

        // ---- Edit

        [TestMethod]
        [TestCategory("Integration")]
        public void Unchanged_link_to_a_former_or_deleted_pilot_does_not_stop_a_save()
        {
            foreach (var pilot in new[] { FormerPilot(), DeletedPilot() })
            {
                var id = AddAccount(pilot);

                AssertSaved(Save(id, pilot, Text(pilot), new[] { "Editor" }));

                Assert.AreEqual("Editor", RolesOf(id));
                Assert.AreEqual(Text(pilot), Account(id).BoundToPilotId);
                Assert.AreEqual(0, ((IEnumerable<string>)EditPage(id).ViewData.Eval("WorkingRoles")).Count(), "The role doesn't work");
                AssertSaved(Save(id, pilot, Text(pilot)));
                Assert.AreEqual("", RolesOf(id));
                using (var db = new ApplicationDbContext())
                {
                    db.Users.Remove(db.Users.Single(u => u.Id == id));
                    db.SaveChanges();
                }
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_and_role_can_be_given_in_the_same_save()
        {
            var id = AddAccount(null);

            AssertSaved(Save(id, null, Text(_pilotId), new[] { "Manager" }));

            Assert.AreEqual(Text(_pilotId), Account(id).BoundToPilotId);
            Assert.AreEqual(OwnEmail, Account(id).Email, "Choosing a pilot never changes the address");
            Assert.AreEqual(true, EditPage(id).ViewData.Eval("Pilot.AddressDiffers"));
            AssertRoleWorks(SignedIn(OwnEmail), "Manager", Club);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Link_is_saved_together_with_a_removed_role()
        {
            var id = AddAccount(null, "Manager", "Editor");

            AssertSaved(Save(id, null, Text(_pilotId), new[] { "Editor" }));

            Assert.AreEqual(Text(_pilotId), Account(id).BoundToPilotId);
            Assert.AreEqual("Editor", RolesOf(id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Open_session_follows_the_link_at_once()
        {
            var other = AddPilot("Other " + _name, otherClub: true);
            var id = AddAccount(_pilotId, "Manager");
            var stamp = Account(id).SecurityStamp;
            var person = SignedIn(OwnEmail);
            AssertRoleWorks(person, "Manager", Club);

            AssertSaved(Save(id, _pilotId, Text(other), new[] { "Manager" }));
            AssertRoleWorks(person, "Manager", OtherClub);
            AssertNoRole(person, Club);

            AssertSaved(Save(id, other, "", new[] { "Manager" }));
            Assert.IsNull(Account(id).BoundToPilotId);
            AssertNoRole(person, Club);
            AssertNoRole(person, OtherClub);

            Assert.IsNotNull(person.Visitor(), "Still signed in");
            Assert.AreEqual(stamp, Account(id).SecurityStamp);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Pilot_that_can_not_be_chosen_is_refused_on_edit()
        {
            var id = AddAccount(_pilotId, "Manager");
            foreach (var pilot in new[] { Text(FormerPilot()), Text(DeletedPilot()), "0", "abc" })
                AssertEditRefused(NotActive, id, () => Save(id, _pilotId, pilot, new[] { "Manager" }));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Name_that_was_not_chosen_from_the_list_is_refused_on_edit()
        {
            var id = AddAccount(_pilotId, "Manager");

            AssertEditRefused(NotFromList, id, () => Save(id, _pilotId, "", new[] { "Manager" }, search: "Søren"));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Link_that_was_changed_meanwhile_is_not_overwritten()
        {
            var other = AddPilot("Other " + _name, otherClub: true);
            var id = AddAccount(other);

            // Opened without a link, or with another one. Nothing chosen, another chosen, or removed
            foreach (var form in new[] { new[] { "", "" }, new[] { "", Text(_pilotId) }, new[] { Text(_pilotId), Text(_pilotId) }, new[] { Text(_pilotId), "" } })
            {
                var opened = form[0] == "" ? (int?)null : int.Parse(form[0]);
                var page = AssertEditRefused(LinkChanged, id, () => Save(id, opened, form[1], new[] { "Editor" }));

                // The current link is shown, and is what the next save starts from
                Assert.AreEqual(other, page.ViewData.Eval("Pilot.Linked.Id"));
                Assert.AreEqual(Text(other), page.ViewData.Eval("Pilot.LinkedPilotId"));
                Assert.AreEqual(Text(other), page.ViewData.Eval("Pilot.PilotId"));
                AssertRoleList(page, "Editor");
            }

            // A form without the fields
            AssertEditRefused(LinkChanged, id, () => _admin.Post<UsersAdminController>("Edit", new NameValueCollection { { "Id", id }, { "Email", OwnEmail }, { "EmailConfirmed", "true" } }));

            // Already the chosen one
            AssertSaved(Save(id, _pilotId, Text(other), new[] { "Editor" }));
            Assert.AreEqual(Text(other), Account(id).BoundToPilotId);
            Assert.AreEqual("Editor", RolesOf(id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Link_needs_a_valid_address()
        {
            var id = Add(new ApplicationUser { UserName = "not an address " + _tag, Email = "not an address " + _tag, EmailConfirmed = true }, null);
            var before = Stored(id);

            var result = Save(id, null, Text(_pilotId), email: "not an address " + _tag);

            Assert.AreNotEqual("", Errors(result));
            Assert.AreEqual(before, Stored(id));
            AssertSaved(Save(id, null, Text(_pilotId), email: OwnEmail));
            Assert.AreEqual(Text(_pilotId), Account(id).BoundToPilotId);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Refused_role_leaves_the_link_as_it_was()
        {
            var id = AddAccount(null);

            AssertEditRefused(RoleGrantPolicy.AddressNotConfirmedText, id, () => Save(id, null, Text(_pilotId), new[] { "Manager" }, mark: false));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Posted_pilot_is_ignored_for_an_sms_account()
        {
            var other = AddPilot("Other " + _name, otherClub: true);
            var id = AddSmsAccount(_pilotId, "Manager");
            var before = Stored(id);

            AssertSaved(Save(id, _pilotId, Text(other), new[] { "Manager" }));
            AssertSaved(Save(id, null, "", new[] { "Manager" }, search: "Søren"));
            Assert.AreEqual(before, Stored(id));

            var page = EditPage(id);
            Assert.AreEqual(_pilotId, page.ViewData.Eval("Pilot.Linked.Id"));
            Assert.AreEqual(0, ((IEnumerable<string>)page.ViewData.Eval("WorkingRoles")).Count());

            AssertSaved(Save(id, null, Text(other)));
            Assert.AreEqual("", RolesOf(id), "Roles can still be removed");
            Assert.AreEqual(Text(_pilotId), Account(id).BoundToPilotId);
        }

        // ---- Settings

        [TestMethod]
        [TestCategory("Integration")]
        public void Settings_keeps_the_choice_but_does_not_offer_it()
        {
            var id = Created(Create(OwnEmail, Text(_pilotId), new[] { "Manager" }));
            var other = AddPilot("Other " + _name);
            var person = SignedIn(OwnEmail);

            var settings = (ManagePilotBindingViewModel)((PartialViewResult)person.Get<ManageController>("ManagePilotBindingPartial")).Model;
            Assert.AreEqual(_pilotId, settings.CurrentPilotBinding.PilotId);
            Assert.AreEqual(0, settings.PotentialPilotBindings.Count);
            Assert.AreEqual(Text(_pilotId), Account(id).BoundToPilotId);

            person.Post<ManageController>("LinkPilot", new NameValueCollection { { "pilot", Text(other) } });
            Assert.AreEqual(Text(_pilotId), Account(id).BoundToPilotId, "The person can't choose a pilot that doesn't match");
        }

        /// <summary>Gives the role row a role that doesn't exist, so the database itself refuses it.</summary>
        private sealed class RefuseRoleRow : IDbCommandInterceptor
        {
            public int Count { get; private set; }

            private void Change(DbCommand command)
            {
                if (!command.CommandText.Contains("INSERT [dbo].[AspNetUserRoles]"))
                    return;
                Count++;
                command.Parameters[1].Value = "no-such-role";
            }

            public void NonQueryExecuting(DbCommand command, DbCommandInterceptionContext<int> interceptionContext) => Change(command);
            public void NonQueryExecuted(DbCommand command, DbCommandInterceptionContext<int> interceptionContext) { }
            public void ReaderExecuting(DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext) => Change(command);
            public void ReaderExecuted(DbCommand command, DbCommandInterceptionContext<DbDataReader> interceptionContext) { }
            public void ScalarExecuting(DbCommand command, DbCommandInterceptionContext<object> interceptionContext) => Change(command);
            public void ScalarExecuted(DbCommand command, DbCommandInterceptionContext<object> interceptionContext) { }
        }

        private sealed class Log : TraceListener
        {
            private readonly StringBuilder _text = new StringBuilder();
            public string Text => _text.ToString();
            public override void Write(string message) => _text.Append(message);
            public override void WriteLine(string message) => _text.AppendLine(message);
        }
    }
}
