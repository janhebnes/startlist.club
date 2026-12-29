using System;
using System.Linq;
using FlightJournal.Web.Validators;

namespace FlightJournal.Web.Models
{
    /// <summary>
    /// Single source of truth for which pilot profiles an account matches: a confirmed e-mail or phone number in common.
    /// Empty, unconfirmed or unreadable contact details never match.
    /// </summary>
    public static class PilotLinkPolicy
    {
        /// <summary>The user's confirmed e-mail in comparable form, or null when it can't be used.</summary>
        public static string ConfirmedEmail(ApplicationUser user)
        {
            // SMS accounts have the phone number as user name and a generated e-mail
            if (user == null || !user.EmailConfirmed || (user.UserName ?? "").StartsWith("+", StringComparison.Ordinal))
                return null;
            var email = EmailValidator.ParseEmail(user.Email);
            return string.IsNullOrWhiteSpace(email) ? null : email;
        }

        /// <summary>The user's confirmed phone number in comparable form, or null when it can't be used.</summary>
        public static string ConfirmedPhone(ApplicationUser user)
        {
            return user != null && user.PhoneNumberConfirmed ? ComparablePhone(user.PhoneNumber) : null;
        }

        /// <summary>The pilot exists and the membership hasn't ended. A link to any other pilot gives no access.</summary>
        public static bool IsActive(Pilot pilot, DateTime now)
        {
            return pilot != null && !(pilot.ExitDate.HasValue && pilot.ExitDate.Value < now);
        }

        public static bool CanLink(ApplicationUser user, Pilot pilot, DateTime now)
        {
            if (!IsActive(pilot, now))
                return false;
            var email = ConfirmedEmail(user);
            if (email != null && email == EmailValidator.ParseEmail(pilot.Email))
                return true;
            var phone = ConfirmedPhone(user);
            return phone != null && phone == ComparablePhone(pilot.MobilNumber);
        }

        /// <summary>
        /// The number in one form, however it is written, or null when it can't be read. Requires a country code; a number without
        /// one is never guessed.
        /// </summary>
        public static string ComparablePhone(string number)
        {
            var n = (number ?? "").Replace(" ", "");
            if (n.StartsWith("00", StringComparison.Ordinal))
                n = "+" + n.Substring(2);
            return n.Length >= 9 && n[0] == '+' && n.Skip(1).All(c => c >= '0' && c <= '9') ? n : null;
        }
    }
}
