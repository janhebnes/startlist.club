using System.Collections.Generic;
using System.Web;
using FlightJournal.Web.Models.Training;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class TrainingNoteHtmlTest
    {
        // Synthetic text only
        private const string Note = "<b>Øvelse</b> & 'let' vind på Åsen";

        private static KeyValuePair<string, IEnumerable<string>> Phase(string name, params string[] comments)
        {
            return new KeyValuePair<string, IEnumerable<string>>(name, comments);
        }

        private static string Format(string note, string separator, params KeyValuePair<string, IEnumerable<string>>[] phases)
        {
            return TrainingNoteHtml.Format(note, phases, separator).ToHtmlString();
        }

        [TestMethod]
        public void Note_is_shown_exactly_as_typed()
        {
            var html = Format(Note, ",");

            Assert.IsFalse(html.Contains("<"), html);
            Assert.AreEqual(Note, HttpUtility.HtmlDecode(html));
        }

        [TestMethod]
        public void Line_breaks_in_a_note_are_kept_as_they_are()
        {
            Assert.AreEqual("First\r\nSecond", Format("First\r\nSecond", ","));
        }

        [TestMethod]
        public void Catalogue_comment_keeps_its_formatting_next_to_a_note()
        {
            var html = Format(Note, ",", Phase("Landing", "<b>Sen</b>"));

            StringAssert.EndsWith(html, " - Landing: <b>Sen</b>");
            Assert.AreEqual(Note + " - Landing: <b>Sen</b>", HttpUtility.HtmlDecode(html));
        }

        [TestMethod]
        public void Phase_name_is_shown_exactly_as_typed()
        {
            var html = Format(null, ",", Phase("Start & <spil>", "Fin"));

            Assert.AreEqual("Start &amp; &lt;spil&gt;: Fin", html);
        }

        [TestMethod]
        public void No_note_and_no_comments_give_an_empty_text()
        {
            Assert.AreEqual("", Format(null, ","));
            Assert.AreEqual("", Format("", ","));
            Assert.AreEqual("", TrainingNoteHtml.Format(null, null, ",").ToHtmlString());
            Assert.AreEqual("Launch: Late", Format("", ",", Phase("Launch", "Late")));
        }

        [TestMethod]
        public void Plain_text_is_joined_with_either_comment_separator()
        {
            var phases = new[] { Phase("Launch", "Early", "Late"), Phase("Landing", "Long") };

            Assert.AreEqual("Test note - Launch: Early,Late - Landing: Long", Format("Test note", ",", phases));
            Assert.AreEqual("Test note - Launch: Early, Late - Landing: Long", Format("Test note", ", ", phases));
        }
    }
}
