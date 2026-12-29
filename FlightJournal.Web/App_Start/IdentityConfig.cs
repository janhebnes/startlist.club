using System.Configuration;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Net.NetworkInformation;
using System.Security.Claims;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.AspNet.Identity.Owin;
using Microsoft.Owin;
using Microsoft.Owin.Security;
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Data.Entity.Infrastructure;
using System.Data.SqlClient;
using System.Security;
using System.Threading.Tasks;
using System.Web;
using FlightJournal.Web.Configuration;
using FlightJournal.Web.Validators;
using Microsoft.Ajax.Utilities;
using Twilio.Exceptions;
using Twilio.Types;
using Twilio.Rest.Api.V2010.Account;

namespace FlightJournal.Web.Models
{
    // Configure the application user manager used in this application. UserManager is defined in ASP.NET Identity and is used by the application.

    public class ApplicationUserManager : UserManager<ApplicationUser>
    {
        public ApplicationUserManager(IUserStore<ApplicationUser> store)
            : base(store)
        {
        }

        public static ApplicationUserManager Create(IdentityFactoryOptions<ApplicationUserManager> options, IOwinContext context)
        {
            var manager = new ApplicationUserManager(new UserStore<ApplicationUser>(context.Get<ApplicationDbContext>()));
            // Configure validation logic for usernames
            manager.UserValidator = new UserValidator<ApplicationUser>(manager)
            {
                AllowOnlyAlphanumericUserNames = false,
                RequireUniqueEmail = true
            };
            // Configure validation logic for passwords
            manager.PasswordValidator = new PasswordValidator
            {
                RequiredLength = 4, 
                RequireNonLetterOrDigit = false,
                RequireDigit = false,
                RequireLowercase = false,
                RequireUppercase = false,
            };
            // Configure user lockout defaults
            manager.UserLockoutEnabledByDefault = true;
            manager.DefaultAccountLockoutTimeSpan = TimeSpan.FromMinutes(5);
            manager.MaxFailedAccessAttemptsBeforeLockout = 5;
            RegisterTwoFactorProviders(manager);
            manager.EmailService = new EmailService();
            manager.SmsService = new SmsService();
            var dataProtectionProvider = options.DataProtectionProvider;
            if (dataProtectionProvider != null)
            {
                manager.UserTokenProvider = new DataProtectorTokenProvider<ApplicationUser>(dataProtectionProvider.Create("ASP.NET Identity"));
            }
            return manager;
        }

        /// <summary>
        /// Register two factor authentication providers. This application uses Phone and Emails as a step of receiving a code for verifying the user.
        /// </summary>
        /// <remarks>
        /// PhoneCode is registered unconditionally, also when SMS cannot send. If it were only registered when SMS works,
        /// ASP.NET Identity would no longer count it as a valid second factor and would skip two-factor authentication for
        /// users whose only second factor is SMS. When SMS is not usable it is hidden in the UI and refused server-side instead.
        /// </remarks>
        public static void RegisterTwoFactorProviders(ApplicationUserManager manager)
        {
            manager.RegisterTwoFactorProvider("PhoneCode", new PhoneNumberTokenProvider<ApplicationUser>
            {
                MessageFormat = "Your security code is: {0}"
            });
            manager.RegisterTwoFactorProvider("EmailCode", new EmailAccountTokenProvider
            {
                Subject = "SecurityCode",
                BodyFormat = "Your security code is {0}"
            });
        }

        /// <summary>
        /// The number codes are sent to, made for and checked against. For an account that signs in with a number it is always
        /// that number, whatever else is stored.
        /// </summary>
        public override async Task<string> GetPhoneNumberAsync(string userId)
        {
            var user = await FindByIdAsync(userId);
            return SmsAccount.HasNumberAsUserName(user) ? user.UserName : await base.GetPhoneNumberAsync(userId);
        }

        /// <summary>The right code proves that the person has the number the account signs in with.</summary>
        public override async Task<bool> IsPhoneNumberConfirmedAsync(string userId)
        {
            return SmsAccount.HasNumberAsUserName(await FindByIdAsync(userId)) || await base.IsPhoneNumberConfirmedAsync(userId);
        }

        // An SMS account keeps its number and gets no other way to sign in. Otherwise it would no longer be recognised as one.

        public override async Task<IdentityResult> ChangePhoneNumberAsync(string userId, string phoneNumber, string token)
        {
            return SmsAccount.Is(await FindByIdAsync(userId)) ? SignInIsFixed() : await base.ChangePhoneNumberAsync(userId, phoneNumber, token);
        }

        public override async Task<IdentityResult> SetPhoneNumberAsync(string userId, string phoneNumber)
        {
            return SmsAccount.Is(await FindByIdAsync(userId)) ? SignInIsFixed() : await base.SetPhoneNumberAsync(userId, phoneNumber);
        }

        public override async Task<IdentityResult> AddPasswordAsync(string userId, string password)
        {
            return SmsAccount.Is(await FindByIdAsync(userId)) ? SignInIsFixed() : await base.AddPasswordAsync(userId, password);
        }

        public override async Task<IdentityResult> AddLoginAsync(string userId, UserLoginInfo login)
        {
            return SmsAccount.Is(await FindByIdAsync(userId)) ? SignInIsFixed() : await base.AddLoginAsync(userId, login);
        }

        /// <summary>Shown on the page for a password. The other pages have their own text.</summary>
        private static IdentityResult SignInIsFixed()
        {
            return IdentityResult.Failed("This account signs in by SMS. Its phone number can't be changed, and it can't have a password or another login.");
        }

        /// <summary>
        /// All mail to an account goes through here, codes included. An SMS account has no address of its own, so nothing is sent.
        /// </summary>
        public override async Task SendEmailAsync(string userId, string subject, string body)
        {
            if (SmsAccount.Is(await FindByIdAsync(userId)))
            {
                System.Diagnostics.Trace.TraceInformation("Mail not sent: the account signs in by SMS");
                return;
            }
            await base.SendEmailAsync(userId, subject, body);
        }

        /// <summary>Null when the account can have a role, otherwise the refusal. Every method that adds a role asks here.</summary>
        private static IdentityResult RoleRefusal(ApplicationUser user)
        {
            var answer = user == null ? RoleGrant.Allowed : RoleGrantPolicy.For(user);
            return answer == RoleGrant.Allowed ? null : IdentityResult.Failed(RoleGrantPolicy.Text(answer));
        }

        public override async Task<IdentityResult> AddToRoleAsync(string userId, string role)
        {
            return RoleRefusal(await FindByIdAsync(userId)) ?? await base.AddToRoleAsync(userId, role);
        }

        public override async Task<IdentityResult> AddToRolesAsync(string userId, params string[] roles)
        {
            return RoleRefusal(await FindByIdAsync(userId)) ?? await base.AddToRolesAsync(userId, roles);
        }

        /// <summary>
        /// Method to add user to multiple roles
        /// </summary>
        /// <param name="userId">user id</param>
        /// <param name="roles">list of role names</param>
        /// <returns></returns>
        public virtual async Task<IdentityResult> AddUserToRolesAsync(string userId, IList<string> roles)
        {
            var user = await FindByIdAsync(userId);
            if (user == null)
            {
                throw new InvalidOperationException("Invalid user Id");
            }

            return await UpdateWithRolesAsync(user, roles, new string[0]);
        }

        /// <summary>
        /// Creates an account together with its roles, all or nothing. Refused when <see cref="RoleGrantPolicy"/> doesn't allow the
        /// account a role.
        /// </summary>
        public virtual async Task<IdentityResult> CreateWithRolesAsync(ApplicationUser user, string password, IList<string> roles)
        {
            if (roles.Any())
            {
                var refusal = RoleRefusal(user);
                if (refusal != null)
                    return refusal;

                // Not the store's AddToRoleAsync: its row would stay behind in the request if the account is refused
                var ids = await ((UserStore<ApplicationUser>)Store).Context.Set<IdentityRole>().Where(r => roles.Contains(r.Name)).Select(r => r.Id).ToListAsync();
                foreach (var id in ids)
                    user.Roles.Add(new IdentityUserRole { UserId = user.Id, RoleId = id });
            }

            try
            {
                return await CreateAsync(user, password);
            }
            catch (DbUpdateException exception) when (IsRefusedByDatabase(exception))
            {
                return IdentityResult.Failed("The database refused the account.");
            }
        }

        /// <summary>
        /// A key or a unique index refused a row, so the database took back the whole save. After any other error, such as a lost
        /// connection, it is not known whether something was saved.
        /// </summary>
        private static bool IsRefusedByDatabase(DbUpdateException exception)
        {
            var number = (exception.GetBaseException() as SqlException)?.Number;
            return number == 547 || number == 2601 || number == 2627;
        }

        /// <summary>
        /// Saves the changes to an account together with its roles, all or nothing. Refused when the account would end with a role
        /// that <see cref="RoleGrantPolicy"/> doesn't allow.
        /// </summary>
        public virtual async Task<IdentityResult> UpdateWithRolesAsync(ApplicationUser user, IList<string> rolesToAdd, IList<string> rolesToRemove)
        {
            var userRoleStore = (IUserRoleStore<ApplicationUser, string>)Store;
            var userRoles = await userRoleStore.GetRolesAsync(user);

            if (userRoles.Except(rolesToRemove).Union(rolesToAdd).Any())
            {
                var refusal = RoleRefusal(user);
                if (refusal != null)
                    return refusal;
            }

            foreach (var role in rolesToRemove.Where(userRoles.Contains))
            {
                await userRoleStore.RemoveFromRoleAsync(user, role);
            }
            foreach (var role in rolesToAdd.Where(role => !userRoles.Contains(role)))
            {
                await userRoleStore.AddToRoleAsync(user, role);
            }

            // Call update once when all roles are changed
            return await UpdateAsync(user);
        }

        /// <summary>
        /// Remove user from multiple roles. Always possible, so the address of the account is not validated.
        /// </summary>
        /// <param name="userId">user id</param>
        /// <param name="roles">list of role names</param>
        /// <returns></returns>
        public virtual async Task<IdentityResult> RemoveUserFromRolesAsync(string userId, IList<string> roles)
        {
            var userRoleStore = (IUserRoleStore<ApplicationUser, string>) Store;

            var user = await FindByIdAsync(userId).ConfigureAwait(false);
            if (user == null)
            {
                throw new InvalidOperationException("Invalid user Id");
            }

            var userRoles = await userRoleStore.GetRolesAsync(user).ConfigureAwait(false);
            // Remove user to each role using UserRoleStore
            foreach (var role in roles.Where(userRoles.Contains))
            {
                await userRoleStore.RemoveFromRoleAsync(user, role).ConfigureAwait(false);
            }

            // Save once when all roles are removed
            await Store.UpdateAsync(user).ConfigureAwait(false);
            return IdentityResult.Success;
        }
    }

    // Configure the RoleManager used in the application. RoleManager is defined in the ASP.NET Identity core assembly
    public class ApplicationRoleManager : RoleManager<IdentityRole>
    {
        public ApplicationRoleManager(IRoleStore<IdentityRole,string> roleStore)
            : base(roleStore)
        {
        }

        public static ApplicationRoleManager Create(IdentityFactoryOptions<ApplicationRoleManager> options, IOwinContext context)
        {
            var manager = new ApplicationRoleManager(new RoleStore<IdentityRole>(context.Get<ApplicationDbContext>()));

            return manager;
        }
    }

    public class EmailService : IIdentityMessageService
    {
        public Task SendAsync(IdentityMessage message)
        {
            // Plug in your email service here to send an email.

            try
            {
                // Local testing of email send operation can be done with e.g. Papercut (we lover papercut)
                // https://github.com/ChangemakerStudios/Papercut-SMTP/releases

                using (SmtpClient smtpClient = new SmtpClient())
                {
                    smtpClient.Host = Settings.MailSmtpHost;
                    smtpClient.Port = Settings.MailSmtpPort;
                    if (Settings.MailSmtpPort == 587)
                    {
                        smtpClient.EnableSsl = true;
                        smtpClient.UseDefaultCredentials = false;
                    }
                    smtpClient.Credentials = new System.Net.NetworkCredential(Settings.MailSmtpUserName, Settings.MailSmtpPassword);
                    using (MailMessage mail = new MailMessage())
                    {
                        //mail.From = new MailAddress("no-reply@startlist.club", "Startlist.club");
                        mail.From = new MailAddress(Settings.MailFrom);
                        mail.To.Add(new MailAddress(message.Destination));
                        mail.Subject = message.Subject;
                        mail.Body = message.Body;

                        smtpClient.Send(mail);
                    }
                }

                return Task.FromResult(0);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Trace.TraceError($"Failed to send to {message.Destination} from {Settings.MailFrom} with host {Settings.MailSmtpHost}:{Settings.MailSmtpPort} and user {Settings.MailSmtpUserName} and exception {exception}");
                throw new Exception($"Failed to send to {message.Destination} from {Settings.MailFrom}", exception);
            }
        }
    }

    public class SmsService : IIdentityMessageService
    {
        public Task SendAsync(IdentityMessage message)
        {
            var config = Settings.TwilioSms;
            if (config.Mode == TwilioSmsMode.NotConfigured)
                return Task.FromResult(1);                       // unchanged: no SMS configured
            if (config.Mode == TwilioSmsMode.Misconfigured)
                throw Report(new SmsDeliveryException(null, null, config.Mode, null), config.Problem);

            try
            {
                var options = new CreateMessageOptions(new PhoneNumber(message.Destination))
                {
                    From = new PhoneNumber(config.FromNumber),
                    Body = message.Body
                };
                // An explicit client per send: region and edge stay local to this request (the static Twilio client is process-wide)
                var sent = MessageResource.Create(options, client: config.CreateClient());
                if (sent.Sid == null || sent.ErrorCode != null)
                    throw Report(new SmsDeliveryException(sent.ErrorCode, null, config.Mode, config.Region), null);
                return Task.FromResult(0);
            }
            catch (ApiException ex)
            {
                throw Report(SmsDeliveryException.From(ex, config), null);
            }
            catch (TwilioException ex)
            {
                // Connection, timeout or authentication failure; after ApiException, which is the more specific type.
                // Only the exception type name is reported, never its message.
                throw Report(SmsDeliveryException.From(ex, config), ex.GetType().Name);
            }
        }

        /// <summary>One telemetry record per failure: codes only, no phone number, body or Twilio message text.</summary>
        private static SmsDeliveryException Report(SmsDeliveryException ex, string problem)
        {
            var props = new Dictionary<string, string>
            {
                ["twilioCode"] = ex.TwilioCode?.ToString() ?? "",
                ["twilioStatus"] = ex.TwilioStatus?.ToString() ?? "",
                ["twilioMode"] = ex.Mode.ToString(),
                ["twilioRegion"] = ex.Region ?? "us1",
                ["problem"] = problem ?? ""
            };
            new Microsoft.ApplicationInsights.TelemetryClient().TrackException(ex, props);
            System.Diagnostics.Trace.TraceError(ex.Message + (problem != null ? " " + problem : ""));
            return ex;
        }
    }


    public enum SignInStatus
    {
        Success,
        UnConfirmed,
        LockedOut,
        RequiresTwoFactorAuthentication,
        Failure,
        /// <summary>The sign-in has used up its wrong codes. It continues with a new code; the account isn't locked.</summary>
        NewCodeNeeded,
        /// <summary>The sign-in has been open for too long, or was never started. It must be started again.</summary>
        Expired
    }

    // These help with sign and two factor (will possibly be moved into identity framework itself)
    public class SignInHelper
    {
        public SignInHelper(ApplicationUserManager userManager, IAuthenticationManager authManager, AttemptLimiter attempts = null)
        {
            UserManager = userManager;
            AuthenticationManager = authManager;
            _attempts = attempts ?? AttemptLimiter.Shared;
        }

        private readonly AttemptLimiter _attempts;

        public ApplicationUserManager UserManager { get; private set; }
        public IAuthenticationManager AuthenticationManager { get; private set; }

        /// <summary>
        /// Kept in the two-factor cookie for each code that is sent: when, and a random id. Wrong codes are counted for it, and
        /// never for the account or the number, so nobody can use up somebody else's attempts.
        /// </summary>
        internal const string AttemptClaim = "FlightJournal:SignInAttempt";

        internal static string NewAttempt(DateTime startedUtc)
        {
            return startedUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
        }

        /// <summary>False when the attempt is missing, or older than its count is kept.</summary>
        private bool CanContinue(string attempt)
        {
            return long.TryParse((attempt ?? "").Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                   && _attempts.UtcNow.Ticks - ticks < PhoneCodeLimits.WrongPerSignIn.Window.Ticks;
        }

        private void StartTwoFactor(string userId)
        {
            var identity = new ClaimsIdentity(DefaultAuthenticationTypes.TwoFactorCookie);
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId));
            identity.AddClaim(new Claim(AttemptClaim, NewAttempt(_attempts.UtcNow)));
            AuthenticationManager.SignIn(identity);
        }

        public async Task SignInAsync(ApplicationUser user, bool isPersistent, bool rememberBrowser)
        {
            // Clear any partial cookies from external or two factor partial sign ins
            AuthenticationManager.SignOut(DefaultAuthenticationTypes.ExternalCookie, DefaultAuthenticationTypes.TwoFactorCookie);
            var userIdentity = await user.GenerateUserIdentityAsync(UserManager);
            if (rememberBrowser)
            {
                var rememberBrowserIdentity = AuthenticationManager.CreateTwoFactorRememberBrowserIdentity(user.Id);
                AuthenticationManager.SignIn(new AuthenticationProperties { IsPersistent = isPersistent }, userIdentity, rememberBrowserIdentity);
            }
            else
            {
                AuthenticationManager.SignIn(new AuthenticationProperties { IsPersistent = isPersistent }, userIdentity);
            }
        }

        /// <summary>Sends a new code to the user who is signing in, with a new set of attempts.</summary>
        public async Task<bool> SendTwoFactorCode(string provider)
        {
            var userId = await GetVerifiedUserIdAsync();
            if (!await SendTwoFactorCode(provider, userId))
            {
                return false;
            }
            StartTwoFactor(userId);
            return true;
        }

        public async Task<bool> SendTwoFactorCode(string provider, string userId)
        {
            if (userId == null)
            {
                return false;
            }
            // The library doesn't check this. Nothing would be sent, and the sign-in must not get new attempts for it
            if (!(await UserManager.GetValidTwoFactorProvidersAsync(userId)).Contains(provider))
            {
                return false;
            }

            var token = await UserManager.GenerateTwoFactorTokenAsync(userId, provider);
            // See IdentityConfig.cs to plug in Email/SMS services to actually send the code
            try
            {
                await UserManager.NotifyTwoFactorTokenAsync(userId, provider, token);
            }
            catch (SmsDeliveryException)
            {
                // No attempts without a code: a sign-in started by this request is dropped
                AuthenticationManager.AuthenticationResponseGrant = null;
                return false;   // already reported with codes in SmsService; the caller shows "unable to send"
            }
            return true;
        }

        public async Task<string> GetVerifiedUserIdAsync()
        {
            return (await GetTwoFactorIdentityAsync())?.GetUserId();
        }

        private async Task<ClaimsIdentity> GetTwoFactorIdentityAsync()
        {
            var result = await AuthenticationManager.AuthenticateAsync(DefaultAuthenticationTypes.TwoFactorCookie);
            return String.IsNullOrEmpty(result?.Identity?.GetUserId()) ? null : result.Identity;
        }

        public async Task<bool> HasBeenVerified()
        {
            return await GetVerifiedUserIdAsync() != null;
        }

        public async Task<SignInStatus> TwoFactorSignIn(string provider, string code, bool isPersistent, bool rememberBrowser)
        {
            var identity = await GetTwoFactorIdentityAsync();
            if (identity == null)
            {
                return SignInStatus.Expired;
            }
            var user = await UserManager.FindByIdAsync(identity.GetUserId());
            if (user == null)
            {
                return SignInStatus.Failure;
            }
            if (await UserManager.IsLockedOutAsync(user.Id))
            {
                return SignInStatus.LockedOut;
            }
            if (!user.EmailConfirmed)
            {
                return SignInStatus.UnConfirmed;
            }
            var attemptId = identity.FindFirstValue(AttemptClaim);
            if (!CanContinue(attemptId))
            {
                return SignInStatus.Expired;
            }
            // Counted before the code is checked, and given back if it is right
            var wrongCodes = PhoneCodeLimits.WrongPerSignIn.For(attemptId);
            var attempt = _attempts.TryBegin(out _, wrongCodes);
            if (attempt == null)
            {
                return SignInStatus.NewCodeNeeded;
            }
            if (await UserManager.VerifyTwoFactorTokenAsync(user.Id, provider, code))
            {
                _attempts.GiveBack(attempt);
                // When token is verified correctly, clear the access failed count used for lockout
                await UserManager.ResetAccessFailedCountAsync(user.Id);
                await SignInAsync(user, isPersistent, rememberBrowser);
                return SignInStatus.Success;
            }
            // If the token is incorrect, record the failure which also may cause the user to be locked out
            await UserManager.AccessFailedAsync(user.Id);
            if (await UserManager.IsLockedOutAsync(user.Id))
            {
                return SignInStatus.LockedOut;
            }
            return _attempts.Blocking(wrongCodes) != null ? SignInStatus.NewCodeNeeded : SignInStatus.Failure;
        }

        public async Task<SignInStatus> ExternalSignIn(ExternalLoginInfo loginInfo, bool isPersistent)
        {
            var user = await UserManager.FindAsync(loginInfo.Login);
            if (user == null)
            {
                return SignInStatus.Failure;
            }
            if (!user.EmailConfirmed)
            {
                return SignInStatus.UnConfirmed;
            }
            if (await UserManager.IsLockedOutAsync(user.Id))
            {
                return SignInStatus.LockedOut;
            }
            return await SignInOrTwoFactor(user, isPersistent);
        }

        private async Task<SignInStatus> SignInOrTwoFactor(ApplicationUser user, bool isPersistent)
        {
            UpdateLastLogonTimeStamp(user);

            // Validate that the user has valid TwoFactorProvider possible - otherwise the users access to the site is blocked 
            var validTwoFactorProviders = await UserManager.GetValidTwoFactorProvidersAsync(user.Id);

            // An SMS account has no password, so the code is never skipped
            if (SmsAccount.Is(user) ||
                (validTwoFactorProviders.Any() &&
                 await UserManager.GetTwoFactorEnabledAsync(user.Id) &&
                 !await AuthenticationManager.TwoFactorBrowserRememberedAsync(user.Id)))
            {
                StartTwoFactor(user.Id);
                return SignInStatus.RequiresTwoFactorAuthentication;
            }
            await SignInAsync(user, isPersistent, false);
            return SignInStatus.Success;

        }

        /// <summary>
        /// Update LastLogonTimeStamp field on user 
        /// </summary>
        /// <param name="user"></param>
        private static void UpdateLastLogonTimeStamp(ApplicationUser user)
        {
            using (var context = new ApplicationDbContext())
            {
                var applicationUser = context.Users.Find(user.Id);
                if (applicationUser != null)
                {
                    applicationUser.LastLogonTimeStamp = DateTime.Now;
                }
                context.SaveChanges();
            }
        }

        public async Task<SignInStatus> PasswordSignIn(string userName, string password, bool isPersistent, bool shouldLockout)
        {
            // Disallow mobil userName signin through Password SignIn
            if (MobilNumberValidator.IsValid(userName))
            {
                return SignInStatus.Failure;
            }

            var user = await UserManager.FindByNameAsync(userName);
            if (user == null)
            {
                return SignInStatus.Failure;
            }
            if (!user.EmailConfirmed)
            {
                return SignInStatus.UnConfirmed;
            }
            if (await UserManager.IsLockedOutAsync(user.Id))
            {
                return SignInStatus.LockedOut;
            }
            if (await UserManager.CheckPasswordAsync(user, password))
            {
                return await SignInOrTwoFactor(user, isPersistent);
            }
            if (shouldLockout)
            {
                // If lockout is requested, increment access failed count which might lock out the user
                await UserManager.AccessFailedAsync(user.Id);
                if (await UserManager.IsLockedOutAsync(user.Id))
                {
                    return SignInStatus.LockedOut;
                }
            }
            return SignInStatus.Failure;
        }

        public async Task<SignInStatus> MobilSignIn(string userName, bool isPersistent)
        {
            // Restrict MobilSignIn to Only mobil UserName
            if (!MobilNumberValidator.IsValid(userName, true))
            {
                return SignInStatus.Failure;
            }
            var user = await UserManager.FindByNameAsync(userName);
            if (user == null)
            {
                var pilots = MobilNumberValidator.FindPilotsByMobilNumber(userName); // userName is mobil number
                if (!pilots.Any())
                    return SignInStatus.Failure;

                // TODO: Handle multiple pilot profile registration
                if (pilots.Count() > 1)
                    return SignInStatus.Failure;

                // HACK: We only attach to the first pilot profil in this setup.
                var pilot = pilots.First();
                
                // Create mobilPhone Application User, Email is required
                user = new ApplicationUser()
                {
                    UserName = userName,
                    Email = SmsAccount.AddressFor(userName),
                    EmailConfirmed = true,
                    BoundToPilotId = pilot.PilotId.ToString(),
                    PhoneNumberConfirmed = true,
                    PhoneNumber = MobilNumberValidator.ParseMobilNumber(userName),
                    TwoFactorEnabled = true
                };
                var result = UserManager.Create(user);
                if (!result.Succeeded)
                {
                    throw new SecurityException(string.Format("Failed to generate user {0} for {1}", userName, result.Errors.FirstOrDefault()));
                    //return SignInStatus.Failure;
                }
                result = UserManager.SetLockoutEnabled(user.Id, false);
                if (!result.Succeeded)
                {
                    // The sign-in works, but wrong codes could lock the number for everyone who uses it
                    System.Diagnostics.Trace.TraceError("Lockout could not be switched off for a new account that signs in by SMS");
                }
                return await SignInOrTwoFactor(user, isPersistent);
            }
            if (await UserManager.IsLockedOutAsync(user.Id))
            {
                return SignInStatus.LockedOut;
            }
            
            // Password is null we require TwoFactor
            return await SignInOrTwoFactor(user, isPersistent);
        }
    }
}