using System;
using FlightJournal.Web.Translations;

namespace FlightJournal.Web.Models
{
    public enum PilotChoice
    {
        Allowed,
        SignsInBySms,
        NotFound,
        MembershipEnded
    }

    /// <summary>
    /// Single source of truth for which pilot an administrator can choose for an account. Contact details needn't match, because
    /// the administrator answers for the choice. What people can choose for themselves is decided by <see cref="PilotLinkPolicy"/>.
    /// </summary>
    public static class PilotChoicePolicy
    {
        public const string NotActiveText = "The pilot can't be chosen, because the membership has ended or the pilot was deleted.";

        public static PilotChoice For(ApplicationUser user, Pilot pilot, DateTime now)
        {
            // Linked by the phone number when the person signs in
            if (SmsAccount.Is(user))
                return PilotChoice.SignsInBySms;
            if (pilot == null)
                return PilotChoice.NotFound;
            return PilotLinkPolicy.IsActive(pilot, now) ? PilotChoice.Allowed : PilotChoice.MembershipEnded;
        }

        /// <summary>The reason in the visitor's language.</summary>
        public static string Text(PilotChoice answer)
        {
            switch (answer)
            {
                case PilotChoice.SignsInBySms:
                    return RoleGrantPolicy.Text(RoleGrant.SignsInBySms);
                case PilotChoice.NotFound:
                case PilotChoice.MembershipEnded:
                    return Internationalization.GetText(NotActiveText, Internationalization.LanguageCode);
                default:
                    return "";
            }
        }
    }
}
