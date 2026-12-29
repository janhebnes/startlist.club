using System.Linq;
using System.Reflection;
using System.Web.Mvc;
using FlightJournal.Web.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Controllers
{
    /// <summary>Reflection guards so a future edit can't silently open the user administration.</summary>
    [TestClass]
    public class UsersAdminControllerSecurityTest
    {
        private static readonly MethodInfo[] Actions = typeof(UsersAdminController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName).ToArray();

        [TestMethod]
        public void Controller_IsForAdministratorsOnly_AndNotCached()
        {
            var authorize = typeof(UsersAdminController).GetCustomAttributes<AuthorizeAttribute>(false).Single();

            Assert.AreEqual("Administrator", authorize.Roles);
            Assert.AreEqual(string.Empty, authorize.Users);
            Assert.IsTrue(typeof(UsersAdminController).IsDefined(typeof(NoCacheAttribute), false));
        }

        [TestMethod]
        public void NoAction_OverridesTheAccessRule()
        {
            Assert.IsFalse(typeof(UsersAdminController).IsDefined(typeof(AllowAnonymousAttribute), true));
            var overriding = Actions
                .Where(m => m.IsDefined(typeof(AllowAnonymousAttribute), true) || m.IsDefined(typeof(OverrideAuthorizationAttribute), true))
                .Select(m => m.Name).ToList();

            Assert.AreEqual(0, overriding.Count, string.Join(", ", overriding));
        }

        [TestMethod]
        public void ClubManagers_IsAnActionOfThisController()
        {
            Assert.AreEqual(1, Actions.Count(m => m.Name == "ClubManagers"));
        }

        [TestMethod]
        public void EveryPost_ValidatesTheAntiForgeryToken()
        {
            var posts = Actions.Where(m => m.IsDefined(typeof(HttpPostAttribute), true)).ToList();
            var missing = posts.Where(m => !m.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true)).Select(m => m.Name).ToList();

            Assert.AreEqual(5, posts.Count);
            Assert.AreEqual(0, missing.Count, string.Join(", ", missing));
        }

        /// <summary>In an address, the typed names would reach server logs and telemetry.</summary>
        [TestMethod]
        public void SearchForPilots_IsPostOnly()
        {
            foreach (var name in new[] { "FindPilots", "PilotForUser" })
                Assert.IsTrue(Actions.Single(m => m.Name == name).IsDefined(typeof(HttpPostAttribute), true), name);
        }

        /// <summary>The refusal of a text with a tag would quote the text, and errors are sent as telemetry.</summary>
        [TestMethod]
        public void SearchForPilots_AcceptsEveryText()
        {
            var validate = Actions.Single(m => m.Name == "FindPilots").GetCustomAttributes<ValidateInputAttribute>(true).Single();

            Assert.IsFalse(validate.EnableValidation);
        }
    }
}
