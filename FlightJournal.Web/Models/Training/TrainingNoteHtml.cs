using System.Collections.Generic;
using System.Linq;
using System.Web;

namespace FlightJournal.Web.Models.Training
{
    /// <summary>
    /// Formats a flight's note together with its catalogue comments for the flight lists. The note and the phase names are
    /// shown exactly as typed; the comments come from the training catalogue and keep their own formatting.
    /// </summary>
    public static class TrainingNoteHtml
    {
        /// <summary>"Note - Phase: comment,comment - Phase: comment"; empty parts are left out.</summary>
        public static IHtmlString Format(string note, IEnumerable<KeyValuePair<string, IEnumerable<string>>> phaseComments, string commentSeparator)
        {
            var parts = new List<string> { HttpUtility.HtmlEncode(note) };
            if (phaseComments != null)
                parts.AddRange(phaseComments.Select(x => $"{HttpUtility.HtmlEncode(x.Key)}: {string.Join(commentSeparator, x.Value)}"));
            return new HtmlString(string.Join(" - ", parts.Where(x => !string.IsNullOrEmpty(x))));
        }
    }
}
