using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Configuration
{
    /// <summary>
    /// Views let Razor write text, so notes and names are shown exactly as typed. Html.Raw is for fixed or translated
    /// texts, icons and the training catalogue, which has its own formatting. Pure file checks.
    /// </summary>
    [TestClass]
    public class ViewOutputConventionTest
    {
        // Uses of Html.Raw per view. Change a number only when the text is meant to contain formatting.
        private static readonly Dictionary<string, int> ExpectedRawOutput = new Dictionary<string, int>
        {
            ["Club/ClubPresentation.cshtml"] = 1,
            ["CommentaryAdmin/CommentInFlightPhase.cshtml"] = 1,
            ["CommentaryAdmin/Index.cshtml"] = 3,
            ["CommentaryAdmin/_PartialItem.cshtml"] = 1,
            ["CommentaryTypeAdmin/Index.cshtml"] = 1,
            ["CommentaryTypeAdmin/_PartialItem.cshtml"] = 1,
            ["Flight/Edit.cshtml"] = 3,
            ["Flight/PartialGrid.cshtml"] = 1,
            ["Flight/Sample.cshtml"] = 1,
            ["GradingAdmin/Index.cshtml"] = 1,
            ["GradingAdmin/_PartialGrading.cshtml"] = 1,
            ["ManouvreAdmin/Index.cshtml"] = 3,
            ["ManouvreAdmin/_PartialManouvre.cshtml"] = 1,
            ["Report/Index.cshtml"] = 6,
            ["Report/Month.cshtml"] = 2,
            ["Report/Year.cshtml"] = 2,
            ["Shared/_Layout.cshtml"] = 5,
            ["TrainingExerciseAdmin/Index.cshtml"] = 2,
            ["TrainingExerciseAdmin/_PartialTrainingExercise.cshtml"] = 1,
            ["TrainingExerciseAdmin/_PartialTrainingExerciseReadonly.cshtml"] = 2,
            ["TrainingLessonAdmin/Index.cshtml"] = 2,
            ["TrainingLessonAdmin/_PartialTrainingLesson.cshtml"] = 1,
            ["TrainingLessonAdmin/_PartialTrainingLessonReadonly.cshtml"] = 3,
            ["TrainingLog/Edit.cshtml"] = 50,
            ["TrainingLog/SelectTrainingProgram.cshtml"] = 1,
            ["TrainingLog/_PartialTrainingFlightDetails.cshtml"] = 1,
            ["TrainingLog/_PartialTrainingLogView.cshtml"] = 1,
            ["TrainingLogHistory/Index.cshtml"] = 2,
            ["TrainingLogHistory/_PartialExerciseDetailsView.cshtml"] = 2,
            ["TrainingLogHistory/_PartialTrainingFlightDetails.cshtml"] = 1,
            ["TrainingProgramAdmin/Index.cshtml"] = 1,
            ["TrainingProgramAdmin/_PartialTrainingProgram.cshtml"] = 1,
            ["TrainingProgramAdmin/_PartialTrainingProgramReadonly.cshtml"] = 1,
            ["TrainingStatus/Index.cshtml"] = 7,
            ["TrainingStatus/PilotStatusDetails.cshtml"] = 2,
            ["UsersAdmin/ClubManagers.cshtml"] = 1
        };

        private static string ViewFolder =>
            Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "FlightJournal.Web", "Views"));

        private static Dictionary<string, string> Views()
        {
            var views = Directory.GetFiles(ViewFolder, "*.cshtml", SearchOption.AllDirectories)
                .ToDictionary(f => f.Substring(ViewFolder.Length + 1).Replace('\\', '/'), File.ReadAllText);
            Assert.IsTrue(views.Count > 0, "No views found");
            return views;
        }

        [TestMethod]
        public void Views_use_raw_output_only_where_formatting_is_intended()
        {
            var actual = Views()
                .Select(v => new { v.Key, Count = Regex.Matches(v.Value, @"Html\.Raw\(").Count })
                .Where(v => v.Count > 0)
                .ToDictionary(v => v.Key, v => v.Count);

            var differences = actual.Keys.Union(ExpectedRawOutput.Keys)
                .Select(k => new
                {
                    View = k,
                    Expected = ExpectedRawOutput.TryGetValue(k, out var e) ? e : 0,
                    Actual = actual.TryGetValue(k, out var a) ? a : 0
                })
                .Where(d => d.Expected != d.Actual)
                .OrderBy(d => d.View, StringComparer.Ordinal)
                .Select(d => $"{d.View}: expected {d.Expected}, found {d.Actual}")
                .ToList();
            Assert.AreEqual(0, differences.Count, string.Join(Environment.NewLine, differences));
        }

        [TestMethod]
        public void Popup_titles_are_set_as_plain_text()
        {
            var hits = Views()
                .Where(v => Regex.IsMatch(v.Value, @"modal-?title""\)\.html\("))
                .Select(v => v.Key)
                .ToList();
            Assert.AreEqual(0, hits.Count, string.Join(Environment.NewLine, hits));
        }
    }
}
