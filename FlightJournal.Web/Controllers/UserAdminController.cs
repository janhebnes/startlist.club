using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.Owin;
using Microsoft.AspNet.Identity.EntityFramework;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Web;
using System.Web.Mvc;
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
        // GET: /Users/Create
        public async Task<ActionResult> Create()
        {
            //Get the list of Roles
            ViewBag.RoleId = new SelectList(await RoleManager.Roles.ToListAsync(), "Name", "Name");
            return View();
        }

        //
        // POST: /Users/Create
        /// <summary>The account is confirmed from the start. Edit opens afterwards, where roles are given.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Create(RegisterViewModel userViewModel)
        {
            if (!EmailValidator.IsValid(userViewModel.Email))
            {
                ModelState.AddModelError("Email", "Email kunne ikke valideres som værende korrekt email format.");
            }
            else
            {
                userViewModel.Email = EmailValidator.ParseEmail(userViewModel.Email);
            }

            if (ModelState.IsValid)
            {
                var user = new ApplicationUser { UserName = userViewModel.Email, Email = userViewModel.Email, EmailConfirmed = true };
                var result = await UserManager.CreateAsync(user, userViewModel.Password);

                if (!result.Succeeded)
                {
                    ModelState.AddModelError("", result.Errors.First());
                    return View();
                }
                return RedirectToAction("Edit", new { id = user.Id });
            }
            return View();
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

            return EditPage(user, SmsAccount.Is(user), user.Email, user.EmailConfirmed, await UserManager.GetRolesAsync(user.Id));
        }

        private ViewResult EditPage(ApplicationUser user, bool signsInBySms, string email, bool emailConfirmed, ICollection<string> roles)
        {
            return View(new EditUserViewModel()
            {
                Id = user.Id,
                UserName = user.UserName,
                SignsInBySms = signsInBySms,
                Email = email,
                EmailConfirmed = emailConfirmed,
                RolesList = RoleManager.Roles.ToList().OrderBy(r=>r.Name.Length).Select(x => new SelectListItem()
                {
                    Selected = roles.Contains(x.Name),
                    Text = x.Name,
                    Value = x.Name
                }).ToList()
            });
        }

        //
        // POST: /Users/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult> Edit([Bind(Include = "EmailConfirmed,Email,Id")] EditUserViewModel editUser, params string[] selectedRole)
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
            var selected = RoleManager.Roles.Select(r => r.Name).ToList().Intersect(selectedRole ?? new string[] { }).ToList();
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

            if (ModelState.IsValid)
            {
                IdentityResult result;
                if (!emailChanged && !markChanged && !added.Any())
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
            return EditPage(user, signsInBySms, signsInBySms ? email : editUser.Email, emailConfirmed, signsInBySms ? userRoles : selected);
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
