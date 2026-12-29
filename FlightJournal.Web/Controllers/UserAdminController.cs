using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.Owin;
using Microsoft.AspNet.Identity.EntityFramework;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Web;
using System.Web.Mvc;
using FlightJournal.Web.Translations;
using FlightJournal.Web.Validators;

namespace FlightJournal.Web.Controllers
{
    [NoCache]
    [Authorize(Roles = "Administrator")]
    public class UsersAdminController : Controller
    {
        public UsersAdminController()
        {
        }

        public UsersAdminController(ApplicationUserManager userManager, ApplicationRoleManager roleManager)
        {
            UserManager = userManager;
            RoleManager = roleManager;
        }

        private ApplicationUserManager _userManager;
        public ApplicationUserManager UserManager
        {
            get
            {
                return _userManager ?? HttpContext.GetOwinContext().GetUserManager<ApplicationUserManager>();
            }
            private set
            {
                _userManager = value;
            }
        }

        private ApplicationRoleManager _roleManager;
        public ApplicationRoleManager RoleManager
        {
            get
            {
                return _roleManager ?? HttpContext.GetOwinContext().Get<ApplicationRoleManager>();
            }
            private set
            {
                _roleManager = value;
            }
        }

        //
        // GET: /Users/
        public async Task<ActionResult> Index()
        {
            return View(await UserManager.Users.ToListAsync());
        }

        //
        // GET: /UsersAdmin/ClubManagers
        /// <summary>
        /// All club managers and editors, with an e-mail list for writing to them. Read only.
        /// </summary>
        public ActionResult ClubManagers()
        {
            using (var accounts = new ApplicationDbContext())
            using (var flights = new FlightContext())
            {
                return View(ClubRoleOverview.Load(accounts, flights, DateTime.Now));
            }
        }

        //
        // GET: /Users/Details/5
        public async Task<ActionResult> Details(string id)
        {
            if (id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }
            var user = await UserManager.FindByIdAsync(id);

            ViewBag.RoleNames = await UserManager.GetRolesAsync(user.Id);

            return View(user);
        }

        //
        // POST: /UsersAdmin/FindPilots
        /// <summary>
        /// Active pilots by name or club, without contact details. POST, because an address with the typed name would reach the
        /// server log and telemetry. Every text is accepted: the refusal of a text with a tag would quote it in an error.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [ValidateInput(false)]
        public ActionResult FindPilots(string term)
        {
            using (var flights = new FlightContext())
            {
                var found = PilotSearch.Find(flights, term, DateTime.Now);
                return Json(new
                {
                    pilots = found.Pilots.Select(p => new { id = p.PilotId, name = p.ToString(false), club = p.Club?.ShortName }).ToList(),
                    more = found.More
                });
            }
        }

        //
        // POST: /UsersAdmin/PilotForUser
        /// <summary>The chosen pilot, with the address to fill in and the accounts already linked.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult PilotForUser(string pilotId)
        {
            using (var flights = new FlightContext())
            using (var accounts = new ApplicationDbContext())
            {
                var pilot = PilotDetails.Find(flights, accounts, pilotId, DateTime.Now);
                if (pilot == null || !pilot.IsActive)
                {
                    return HttpNotFound();
                }
                return Json(new
                {
                    id = pilot.Id,
                    name = pilot.Name,
                    club = pilot.Club,
                    email = pilot.Email,
                    accounts = pilot.Accounts.Select(a => new { id = a.Id, userName = a.UserName, signsInBySms = a.SignsInBySms }).ToList()
                });
            }
        }

        //
        // GET: /Users/Create
        public ActionResult Create()
        {
            return CreatePage(new CreateUserViewModel());
        }

        private ViewResult CreatePage(CreateUserViewModel userViewModel)
        {
            using (var flights = new FlightContext())
            using (var accounts = new ApplicationDbContext())
            {
                var chosen = PilotDetails.Find(flights, accounts, userViewModel.PilotId, DateTime.Now);
                if (chosen != null && !chosen.IsActive)
                {
                    chosen = null;
                }
                userViewModel.Pilot = new PilotChoiceViewModel
                {
                    // A pilot that can't be chosen leaves the text, so the next save is refused too until the choice is made
                    PilotId = chosen == null ? null : userViewModel.PilotId,
                    SearchText = chosen?.Label ?? userViewModel.PilotSearch,
                    Chosen = chosen,
                    AddressDiffers = AddressDiffers(userViewModel.Email, chosen),
                    FillsAddress = true
                };
            }
            userViewModel.RolesList = RolesList(userViewModel.SelectedRole ?? new string[0]);
            return View(userViewModel);
        }

        private static bool AddressDiffers(string email, PilotDetails pilot)
        {
            var address = EmailValidator.ParseEmail(email);
            return pilot != null && address != "" && address != EmailValidator.ParseEmail(pilot.Email);
        }

        /// <summary>All roles for the page, with the given ones ticked.</summary>
        private List<SelectListItem> RolesList(ICollection<string> ticked, bool onlyRemove = false)
        {
            return RoleManager.Roles.ToList().OrderBy(r => r.Name.Length).Select(r => new SelectListItem
            {
                Selected = ticked.Contains(r.Name),
                Disabled = onlyRemove && !ticked.Contains(r.Name),
                Text = r.Name,
                Value = r.Name
            }).ToList();
        }

        private List<string> KnownRoles(string[] posted)
        {
            return RoleManager.Roles.Select(r => r.Name).ToList().Intersect(posted ?? new string[0]).ToList();
        }

        /// <summary>
        /// Sets the pilot an administrator chose on the account, without saving. Returns null, or the reason why it can't be chosen.
        /// </summary>
        private static string ChoosePilot(ApplicationUser user, string pilotId, string searchText)
        {
            if (string.IsNullOrWhiteSpace(pilotId))
            {
                // A name that was typed but not chosen must not look as if it was
                if (!string.IsNullOrWhiteSpace(searchText))
                {
                    return Internationalization.GetText("Choose a pilot from the list, or clear the field.", Internationalization.LanguageCode);
                }
                user.BoundToPilotId = null;
                return null;
            }

            using (var flights = new FlightContext())
            {
                var pilot = PilotDetails.FindPilot(flights, pilotId);
                var answer = PilotChoicePolicy.For(user, pilot, DateTime.Now);
                if (answer != PilotChoice.Allowed)
                {
                    return PilotChoicePolicy.Text(answer);
                }
                user.BoundToPilotId = pilot.PilotId.ToString(CultureInfo.InvariantCulture);
                return null;
            }
        }

        //
        // POST: /Users/Create
        /// <summary>
        /// The account is confirmed from the start. Account, password, pilot and roles are saved together or not at all. Edit opens
        /// afterwards and shows what was stored.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Create([Bind(Include = "PilotId,PilotSearch,Email,Password,ConfirmPassword,SelectedRole")] CreateUserViewModel userViewModel)
        {
            if (!EmailValidator.IsValid(userViewModel.Email))
            {
                ModelState.AddModelError("Email", "Email kunne ikke valideres som værende korrekt email format.");
            }
            else
            {
                userViewModel.Email = EmailValidator.ParseEmail(userViewModel.Email);
            }

            var user = new ApplicationUser { UserName = userViewModel.Email, Email = userViewModel.Email, EmailConfirmed = true };
            var refusal = ChoosePilot(user, userViewModel.PilotId, userViewModel.PilotSearch);
            if (refusal != null)
            {
                ModelState.AddModelError("", refusal);
            }

            if (ModelState.IsValid)
            {
                var result = await UserManager.CreateWithRolesAsync(user, userViewModel.Password, KnownRoles(userViewModel.SelectedRole));
                if (result.Succeeded)
                {
                    return RedirectToAction("Edit", new { id = user.Id });
                }

                var existing = await UserManager.FindByEmailAsync(userViewModel.Email) ?? await UserManager.FindByNameAsync(userViewModel.Email);
                userViewModel.ExistingAccountId = existing?.Id;
                ModelState.AddModelError("", existing == null
                    ? result.Errors.First()
                    : Internationalization.GetText("An account with this address already exists.", Internationalization.LanguageCode));
            }
            userViewModel.NotSaved = true;
            return CreatePage(userViewModel);
        }

        //
        // GET: /Users/Edit/1
        public async Task<ActionResult> Edit(string id)
        {
            if (id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }
            var user = await UserManager.FindByIdAsync(id);
            if (user == null)
            {
                return HttpNotFound();
            }

            var roles = await UserManager.GetRolesAsync(user.Id);
            var link = user.BoundToPilotId ?? "";
            return EditPage(user, SmsAccount.Is(user), user.Email, user.EmailConfirmed, roles, roles, link, link, null);
        }

        private ViewResult EditPage(ApplicationUser user, bool signsInBySms, string email, bool emailConfirmed, ICollection<string> roles,
            ICollection<string> storedRoles, string storedLink, string chosenLink, string searchText)
        {
            PilotDetails linked, chosen;
            using (var flights = new FlightContext())
            using (var accounts = new ApplicationDbContext())
            {
                linked = PilotDetails.Find(flights, accounts, storedLink, DateTime.Now, user.Id);
                chosen = chosenLink == storedLink ? linked : PilotDetails.Find(flights, accounts, chosenLink, DateTime.Now, user.Id);
            }
            if (chosenLink != storedLink && chosenLink != "" && (chosen == null || !chosen.IsActive))
            {
                // Can't be chosen. The text stays, so the next save is refused too until the choice is made
                chosenLink = string.IsNullOrWhiteSpace(searchText) ? storedLink : "";
                chosen = chosenLink == storedLink ? linked : null;
            }

            return View(new EditUserViewModel()
            {
                Pilot = new PilotChoiceViewModel
                {
                    PilotId = chosenLink,
                    LinkedPilotId = storedLink,
                    SearchText = chosenLink != storedLink && chosen != null ? chosen.Label : searchText,
                    Chosen = chosen,
                    Linked = linked,
                    AddressDiffers = AddressDiffers(email, chosen)
                },
                WorkingRoles = !signsInBySms && linked != null && linked.IsActive
                    ? storedRoles.Where(r => r == "Manager" || r == "Editor").ToList()
                    : new List<string>(),
                Id = user.Id,
                UserName = user.UserName,
                SignsInBySms = signsInBySms,
                Email = email,
                EmailConfirmed = emailConfirmed,
                RolesList = RolesList(roles, signsInBySms)
            });
        }

        //
        // POST: /Users/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Edit([Bind(Include = "EmailConfirmed,Email,Id,PilotId,LinkedPilotId,PilotSearch")] EditUserViewModel editUser, params string[] selectedRole)
        {
            if (editUser.Id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }
            var user = await UserManager.FindByIdAsync(editUser.Id);
            if (user == null)
            {
                return HttpNotFound();
            }

            var userRoles = await UserManager.GetRolesAsync(user.Id);
            var selected = KnownRoles(selectedRole);
            var added = selected.Except(userRoles).ToList();
            var removed = userRoles.Except(selected).ToList();

            // The name, address and mark of an SMS account can't be changed, so what was posted is ignored
            var signsInBySms = SmsAccount.Is(user);
            var email = signsInBySms ? user.Email : EmailValidator.ParseEmail(editUser.Email);
            var emailConfirmed = signsInBySms ? user.EmailConfirmed : editUser.EmailConfirmed;
            var emailChanged = !signsInBySms && email != EmailValidator.ParseEmail(user.Email);
            var markChanged = emailConfirmed != user.EmailConfirmed;

            // Only a new address is validated, so an account with an old invalid one can still be saved
            if (!emailChanged)
            {
                ModelState.Remove("Email");
            }

            // An unchanged link isn't checked, so an account linked to a former member can still be saved
            var storedLink = user.BoundToPilotId ?? "";
            var chosenLink = signsInBySms ? storedLink : editUser.PilotId ?? "";
            var searchText = signsInBySms ? null : editUser.PilotSearch;
            var linkChanged = chosenLink != storedLink || chosenLink == "" && !string.IsNullOrWhiteSpace(searchText);
            if (linkChanged && (editUser.LinkedPilotId ?? "") != storedLink)
            {
                ModelState.AddModelError("", Internationalization.GetText("The link has been changed since you opened the page. Check it and save again.", Internationalization.LanguageCode));
                chosenLink = storedLink;
                searchText = null;
            }
            else if (linkChanged)
            {
                var refusal = ChoosePilot(user, chosenLink, searchText);
                if (refusal != null)
                {
                    ModelState.AddModelError("", refusal);
                }
            }

            if (ModelState.IsValid)
            {
                IdentityResult result;
                if (!emailChanged && !markChanged && !linkChanged && !added.Any())
                {
                    result = removed.Any() ? await UserManager.RemoveUserFromRolesAsync(user.Id, removed) : IdentityResult.Success;
                }
                else
                {
                    if (emailChanged)
                    {
                        user.UserName = email;
                        user.Email = email;
                    }
                    if (emailChanged || markChanged && !emailConfirmed)
                    {
                        // Earlier links and open sessions stop working. A link doesn't say which address it was sent to
                        user.SecurityStamp = Guid.NewGuid().ToString();
                    }
                    user.EmailConfirmed = emailConfirmed;
                    result = await UserManager.UpdateWithRolesAsync(user, added, removed);
                }

                if (result.Succeeded)
                {
                    return RedirectToAction("Index");
                }
                ModelState.AddModelError("", result.Errors.First());
            }
            return EditPage(user, signsInBySms, signsInBySms ? email : editUser.Email, emailConfirmed, signsInBySms ? userRoles : selected, userRoles, storedLink, chosenLink, searchText);
        }

        //
        // GET: /Users/Delete/5
        public async Task<ActionResult> Delete(string id)
        {
            if (id == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }
            var user = await UserManager.FindByIdAsync(id);
            if (user == null)
            {
                return HttpNotFound();
            }
            return View(user);
        }

        //
        // POST: /Users/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> DeleteConfirmed(string id)
        {
            if (ModelState.IsValid)
            {
                if (id == null)
                {
                    return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
                }

                var user = await UserManager.FindByIdAsync(id);
                if (user == null)
                {
                    return HttpNotFound();
                }
                var result = await UserManager.DeleteAsync(user);
                if (!result.Succeeded)
                {
                    ModelState.AddModelError("", result.Errors.First());
                    return View();
                }
                return RedirectToAction("Index");
            }
            return View();
        }
    }
}
