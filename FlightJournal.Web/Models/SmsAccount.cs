using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNet.Identity;

namespace FlightJournal.Web.Models
{
    /// <summary>
    /// Single source of truth for accounts that sign in with a phone number and a code by SMS (<see cref="SignInHelper.MobilSignIn"/>).
    /// They give access to keeping the flight list: no roles, no mail, and always a code by SMS. An e-mail account with a
    /// phone number, or with SMS as the second factor after a password, is not one of them.
    /// </summary>
    public static class SmsAccount
    {
        /// <summary>The .invalid domain is reserved, so nobody can own an address there.</summary>
        private const string AddressDomain = "@sms.invalid";

        /// <summary>An account needs a unique address. This one can't receive mail.</summary>
        public static string AddressFor(string number)
        {
            return number.TrimStart('+') + AddressDomain;
        }

        /// <summary>The user name is the phone number the account signs in with, and the only number its codes go to.</summary>
        public static bool HasNumberAsUserName(ApplicationUser user)
        {
            var userName = user?.UserName ?? "";
            return userName.StartsWith("+", StringComparison.Ordinal) && !userName.Contains("@");
        }

        public static bool Is(ApplicationUser user)
        {
            if (user == null)
                return false;

            if (HasNumberAsUserName(user))
                return true;

            var email = user.Email ?? "";
            if (email.EndsWith(AddressDomain, StringComparison.OrdinalIgnoreCase))
                return true;

            // Saving the account in the user administration replaced the user name with the address, which earlier was the last
            // digit of the number and the pilot's address. Such an account has no other way to sign in.
            return string.IsNullOrEmpty(user.PasswordHash) && !user.Logins.Any()
                   && user.PhoneNumberConfirmed && !string.IsNullOrEmpty(user.PhoneNumber)
                   && email != "" && email[0] == user.PhoneNumber[user.PhoneNumber.Length - 1];
        }
    }

    /// <summary>The code by mail, for e-mail accounts only.</summary>
    public class EmailAccountTokenProvider : EmailTokenProvider<ApplicationUser>
    {
        /// <summary>Decides whether the code is offered. It isn't asked when a code is checked.</summary>
        public override async Task<bool> IsValidProviderForUserAsync(UserManager<ApplicationUser, string> manager, ApplicationUser user)
        {
            return !SmsAccount.Is(user) && await base.IsValidProviderForUserAsync(manager, user);
        }

        public override async Task<bool> ValidateAsync(string purpose, string token, UserManager<ApplicationUser, string> manager, ApplicationUser user)
        {
            return !SmsAccount.Is(user) && await base.ValidateAsync(purpose, token, manager, user);
        }
    }
}
