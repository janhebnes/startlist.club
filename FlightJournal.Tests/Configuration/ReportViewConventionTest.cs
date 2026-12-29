using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Configuration
{
    /// <summary>The report views get names and notes from ReportNames only, so its rule can't be missed. Pure file checks.</summary>
    [TestClass]
    public class ReportViewConventionTest
    {
        private static string ViewFolder =>
            Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "FlightJournal.Web", "Views"));

        private static Dictionary<string, string> ReportViews()
        {
            var files = Directory.GetFiles(Path.Combine(ViewFolder, "Report"), "*.cshtml", SearchOption.AllDirectories)
                .Concat(new[] { Path.Combine(ViewFolder, "Shared", "DisplayTemplates", "Pilots.cshtml") });
            var views = files.ToDictionary(Path.GetFileName, File.ReadAllText);
            Assert.IsTrue(views.Count >= 5, "Views are missing");
            return views;
        }

        [TestMethod]
        public void Report_views_do_not_read_names_or_numbers_themselves()
        {
            const string personal = @"MaskedName|(Pilot|PilotBackseat|Betaler)\??\.(Name|RenderName|ToString|Email|MobilNumber)|MemberId|UnionId|@item\.(Pilot|PilotBackseat|Betaler)\b";
            var hits = ReportViews().SelectMany(v => Regex.Matches(v.Value, personal).Cast<Match>().Select(m => v.Key + ": " + m.Value)).ToList();
            Assert.AreEqual(0, hits.Count, string.Join(Environment.NewLine, hits));
        }

        [TestMethod]
        public void Report_views_show_notes_only_through_the_rule()
        {
            var shown = 0;
            foreach (var view in ReportViews())
            {
                Assert.IsFalse(Regex.IsMatch(view.Value, @"DisplayFor\(\w+ =>\s*\w+\.Description|@\(?\w+\.Description"), view.Key);
                foreach (Match m in Regex.Matches(view.Value, @"DisplayFor\(modelItem => (\w+), ""Description""\)"))
                {
                    shown++;
                    StringAssert.Matches(view.Value, new Regex(@"var " + m.Groups[1].Value + @" = names\.Note\(item\);"), view.Key);
                }
            }
            Assert.AreEqual(2, shown, "The day and the month report show notes");
        }

        [TestMethod]
        public void The_club_pages_do_not_offer_the_old_setting()
        {
            var hits = Directory.GetFiles(Path.Combine(ViewFolder, "Club"), "*.cshtml")
                .Where(f => File.ReadAllText(f).Contains("MaskPilotIdentityIfUserIsNotLoggedIn")).Select(Path.GetFileName).ToList();
            Assert.AreEqual(0, hits.Count, string.Join(Environment.NewLine, hits));
        }
    }
}
