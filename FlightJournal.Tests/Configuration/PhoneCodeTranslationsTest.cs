using System.IO;
using FlightJournal.Web.Translations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Configuration
{
    /// <summary>The texts about phone codes exist in every language of the site.</summary>
    [TestClass]
    public class PhoneCodeTranslationsTest
    {
        private static readonly string[] Texts =
        {
            "The code is not correct. Check it and try again.",
            "Too many wrong codes. Wait 15 minutes, and then request a new code.",
            "The phone number cannot be confirmed right now. Try again tomorrow.",
            "A code has just been sent. Wait a minute before you request a new one.",
            "The code could not be sent right now. Try again later.",
            "Too many wrong codes. Request a new code.",
            "The sign-in has expired. Request a new code.",
            "The sign-in has expired. Sign in again."
        };

        private static string TranslationsFolder()
        {
            var folder = new DirectoryInfo(Path.GetDirectoryName(typeof(PhoneCodeTranslationsTest).Assembly.Location));
            while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "FlightJournal.Web", "Translations")))
                folder = folder.Parent;
            Assert.IsNotNull(folder, "The source folder was not found");
            return Path.Combine(folder.FullName, "FlightJournal.Web", "Translations");
        }

        [TestMethod]
        public void AllTexts_AreTranslated()
        {
            foreach (var language in new[] { "da", "no", "sv" })
            {
                var localization = new Localization(Path.Combine(TranslationsFolder(), language, "LC_MESSAGES", "messages.po"));
                foreach (var text in Texts)
                {
                    Assert.IsTrue(localization.Messages.ContainsKey(text), language + " lacks: " + text);
                    Assert.AreNotEqual(text, localization.GetMessage(text), language + " is not translated: " + text);
                }
            }
        }

        [TestMethod]
        public void AllTexts_AreListedInEnglishAndTheTemplate()
        {
            foreach (var file in new[] { Path.Combine("en", "LC_MESSAGES", "messages.po"), "messages.pot" })
            {
                var localization = new Localization(Path.Combine(TranslationsFolder(), file));
                foreach (var text in Texts)
                    Assert.IsTrue(localization.Messages.ContainsKey(text), file + " lacks: " + text);
            }
        }
    }
}
