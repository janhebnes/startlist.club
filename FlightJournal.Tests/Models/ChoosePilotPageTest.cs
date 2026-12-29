using System;
using System.IO;
using System.Linq;
using FlightJournal.Web.Translations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    /// <summary>Texts and script for choosing a pilot on the user administration's pages.</summary>
    [TestClass]
    public class ChoosePilotPageTest
    {
        private static readonly string[] Shown =
        {
            "Search by name or club",
            "Only active members can be chosen.",
            "No active pilots found.",
            "More pilots match. Type more of the name.",
            "The address is not the pilot's. Check that you have chosen the right person.",
            "This pilot already has an account:",
            "signs in by SMS",
            "Manager and Editor only work when a pilot is chosen.",
            "Nothing was saved. Type the password again.",
            "{0} in {1}",
            "The role moves from {0} to {1}.",
            "Remove link",
            "Without a pilot the roles Manager and Editor don't work. If one pilot matches the account, it is linked again when the person opens Settings. Remove the role to stop access."
        };

        private static readonly string[] Refusals =
        {
            "Choose a pilot from the list, or clear the field.",
            "The pilot can't be chosen, because the membership has ended or the pilot was deleted.",
            "An account with this address already exists.",
            "The link has been changed since you opened the page. Check it and save again."
        };

        private static string Web => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "FlightJournal.Web"));

        [TestMethod]
        public void Texts_exist_in_every_language()
        {
            var texts = new[] { "da", "no", "sv", "en" }.ToDictionary(l => l, l => new Localization(Path.Combine(Web, "Translations", l, "LC_MESSAGES", "messages.po")));
            foreach (var text in Shown.Concat(Refusals))
            {
                foreach (var language in new[] { "da", "no", "sv" })
                    Assert.AreNotEqual(text, texts[language].GetMessage(text), language + ": " + text);
                Assert.IsTrue(texts["en"].Messages.ContainsKey(text), "en: " + text);
            }
        }

        [TestMethod]
        public void Pages_show_the_texts()
        {
            var pages = string.Concat(new[] { "Create", "Edit", "_PilotChoice", "_Roles" }.Select(v => File.ReadAllText(Path.Combine(Web, "Views", "UsersAdmin", v + ".cshtml"))));
            foreach (var text in Shown)
                StringAssert.Contains(pages, "_(\"" + text + "\"");
        }

        [TestMethod]
        public void Script_inserts_names_as_text()
        {
            var script = File.ReadAllText(Path.Combine(Web, "Scripts", "choose-pilot.js"));

            foreach (var unsafeCall in new[] { ".html(", "innerHTML", "insertAdjacentHTML", "document.write" })
                Assert.IsFalse(script.Contains(unsafeCall), unsafeCall);
        }
    }
}
