using FlightJournal.Web.Translations;

namespace FlightJournal.Web.Models
{
    public enum RoleGrant
    {
        Allowed,
        SignsInBySms,
        AddressNotConfirmed
    }

    /// <summary>
    /// Single source of truth for which accounts can have a role: e-mail accounts with a confirmed address. An administrator's
    /// own mark counts as confirmed. The account is judged as it is about to be saved, so the mark and the role can come together.
    /// </summary>
    public static class RoleGrantPolicy
    {
        public const string SignsInBySmsText = "This account signs in by SMS and can't have a role. Give the role to the person's own account with an e-mail address. If there is none, create one.";
        public const string AddressNotConfirmedText = "An account with a role must have a verified address. Set the mark if you know that the address belongs to the person, or remove the roles.";

        public static RoleGrant For(ApplicationUser user)
        {
            if (SmsAccount.Is(user))
                return RoleGrant.SignsInBySms;
            return user.EmailConfirmed ? RoleGrant.Allowed : RoleGrant.AddressNotConfirmed;
        }

        /// <summary>The reason in the visitor's language.</summary>
        public static string Text(RoleGrant answer)
        {
            switch (answer)
            {
                case RoleGrant.SignsInBySms:
                    return Internationalization.GetText(SignsInBySmsText, Internationalization.LanguageCode);
                case RoleGrant.AddressNotConfirmed:
                    return Internationalization.GetText(AddressNotConfirmedText, Internationalization.LanguageCode);
                default:
                    return "";
            }
        }
    }
}
