using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;

namespace FlightJournal.Web.Models
{
    /// <summary>What the overview needs to know about an account.</summary>
    public sealed class ClubRoleAccount
    {
        public string Id { get; set; }
        public string UserName { get; set; }
        public string Email { get; set; }
        public bool EmailConfirmed { get; set; }
        public string PhoneNumber { get; set; }
        public bool PhoneNumberConfirmed { get; set; }
        public bool HasPassword { get; set; }
        public bool HasExternalLogin { get; set; }
        public DateTime? LastLogon { get; set; }
        public string BoundToPilotId { get; set; }
        public bool IsManager { get; set; }
        public bool IsEditor { get; set; }
    }

    /// <summary>What the overview needs to know about the pilot an account is linked to.</summary>
    public sealed class ClubRolePilot
    {
        public int PilotId { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public DateTime? ExitDate { get; set; }
        public int ClubId { get; set; }
        public string ClubShortName { get; set; }
    }

    public enum ClubRoleStatus { Active, NoPilot, MembershipEnded }

    /// <summary>One account with the Manager or Editor role.</summary>
    public sealed class ClubRoleRow
    {
        public ClubRoleAccount Account { get; set; }

        /// <summary>The linked pilot, also when the membership has ended; null when no pilot is linked.</summary>
        public ClubRolePilot Pilot { get; set; }
        public ClubRoleStatus Status { get; set; }
        public bool HasGeneratedEmail { get; set; }
        public bool IsLastLogonOld { get; set; }
    }

    /// <summary>The addresses for one choice of roles.</summary>
    public sealed class ClubRoleMailList
    {
        public List<string> Addresses { get; set; }

        /// <summary>Working roles left out because the address is not confirmed.</summary>
        public int Unconfirmed { get; set; }

        /// <summary>Working roles left out because the address was made up by the SMS sign-in.</summary>
        public int Generated { get; set; }

        public string Text => string.Join("; ", Addresses);
    }

    /// <summary>All club managers and editors, and the clubs that have no working manager.</summary>
    public sealed class ClubRoleOverview
    {
        private const string ManagerRole = "Manager";
        private const string EditorRole = "Editor";

        private ClubRoleOverview() { }

        /// <summary>By club, then role; accounts without a pilot last.</summary>
        public List<ClubRoleRow> Rows { get; private set; }
        public List<Club> ClubsWithoutManager { get; private set; }

        /// <summary>Four queries, however many accounts there are.</summary>
        public static ClubRoleOverview Load(ApplicationDbContext accounts, FlightContext flights, DateTime now)
        {
            var roles = accounts.Roles.Where(r => r.Name == ManagerRole || r.Name == EditorRole).Select(r => new { r.Id, r.Name }).ToList();
            var managerRoleId = roles.SingleOrDefault(r => r.Name == ManagerRole)?.Id;
            var editorRoleId = roles.SingleOrDefault(r => r.Name == EditorRole)?.Id;

            var users = accounts.Users
                .Where(u => u.Roles.Any(r => r.RoleId == managerRoleId || r.RoleId == editorRoleId))
                .Select(u => new ClubRoleAccount
                {
                    Id = u.Id,
                    UserName = u.UserName,
                    Email = u.Email,
                    EmailConfirmed = u.EmailConfirmed,
                    PhoneNumber = u.PhoneNumber,
                    PhoneNumberConfirmed = u.PhoneNumberConfirmed,
                    HasPassword = u.PasswordHash != null,
                    HasExternalLogin = u.Logins.Any(),
                    LastLogon = u.LastLogonTimeStamp,
                    BoundToPilotId = u.BoundToPilotId,
                    IsManager = u.Roles.Any(r => r.RoleId == managerRoleId),
                    IsEditor = u.Roles.Any(r => r.RoleId == editorRoleId)
                })
                .ToList();

            var pilotIds = users.Select(PilotId).Where(id => id.HasValue).Select(id => id.Value).Distinct().ToList();
            var pilots = flights.Pilots
                .Where(p => pilotIds.Contains(p.PilotId))
                .Select(p => new ClubRolePilot
                {
                    PilotId = p.PilotId,
                    Name = p.Name,
                    Email = p.Email,
                    ExitDate = p.ExitDate,
                    ClubId = p.ClubId,
                    ClubShortName = p.Club.ShortName
                })
                .ToList();

            return Build(users, pilots, flights.Clubs.AsNoTracking().Where(c => c.Visible).ToList(), now);
        }

        public static ClubRoleOverview Build(IEnumerable<ClubRoleAccount> accounts, IEnumerable<ClubRolePilot> pilots, IEnumerable<Club> clubs, DateTime now)
        {
            var pilotsById = pilots.ToDictionary(p => p.PilotId);
            var rows = accounts.Where(a => a.IsManager || a.IsEditor)
                .Select(a =>
                {
                    ClubRolePilot pilot = null;
                    var pilotId = PilotId(a);
                    if (pilotId.HasValue)
                        pilotsById.TryGetValue(pilotId.Value, out pilot);
                    return new ClubRoleRow
                    {
                        Account = a,
                        Pilot = pilot,
                        Status = StatusOf(pilot, now),
                        HasGeneratedEmail = IsGeneratedEmail(a, pilot),
                        IsLastLogonOld = a.LastLogon < now.AddMonths(-12)
                    };
                })
                .OrderBy(r => r.Pilot == null)
                .ThenBy(r => r.Pilot?.ClubShortName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => !r.Account.IsManager)
                .ThenBy(r => r.Pilot?.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            var clubsWithManager = new HashSet<int>(rows.Where(r => r.Account.IsManager && r.Status == ClubRoleStatus.Active).Select(r => r.Pilot.ClubId));
            return new ClubRoleOverview
            {
                Rows = rows,
                ClubsWithoutManager = clubs.Where(c => c.Visible && !clubsWithManager.Contains(c.ClubId))
                    .OrderBy(c => c.ShortName, StringComparer.CurrentCultureIgnoreCase).ToList()
            };
        }

        /// <summary>
        /// Whether a Manager or Editor role works. The only place in the overview that decides it. A role applies in the club
        /// of the linked pilot, as long as the pilot is a member; the same rule as <see cref="ApplicationUser.Pilot"/>.
        /// </summary>
        private static ClubRoleStatus StatusOf(ClubRolePilot pilot, DateTime now)
        {
            if (pilot == null)
                return ClubRoleStatus.NoPilot;
            return pilot.ExitDate < now ? ClubRoleStatus.MembershipEnded : ClubRoleStatus.Active;
        }

        private static int? PilotId(ClubRoleAccount account)
        {
            return int.TryParse(account.BoundToPilotId, out var id) ? id : (int?)null;
        }

        /// <summary>The addresses of working roles, each once, without unconfirmed and generated addresses.</summary>
        public ClubRoleMailList MailList(bool managers, bool editors)
        {
            var working = Rows.Where(r => r.Status == ClubRoleStatus.Active && (managers && r.Account.IsManager || editors && r.Account.IsEditor)).ToList();
            var real = working.Where(r => !r.HasGeneratedEmail).ToList();
            var usable = real.Where(r => r.Account.EmailConfirmed && !string.IsNullOrWhiteSpace(r.Account.Email)).ToList();
            return new ClubRoleMailList
            {
                Addresses = usable.Select(r => r.Account.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Unconfirmed = real.Count - usable.Count,
                Generated = working.Count - real.Count
            };
        }

        /// <summary>
        /// Whether the address was made up when the account was created by the SMS sign-in (SignInHelper.MobilSignIn): the last
        /// digit of the phone number followed by the pilot's address. Nobody receives mail there.
        /// </summary>
        public static bool IsGeneratedEmail(ClubRoleAccount account, ClubRolePilot pilot)
        {
            // The SMS sign-in uses the phone number as user name. Every other way to create an account uses the address.
            if (!string.IsNullOrEmpty(account.UserName) && !account.UserName.Contains("@"))
                return true;

            // Saving the account in the user administration replaces the user name with the address, so look at the address too
            var email = account.Email;
            if (string.IsNullOrEmpty(email) || !char.IsDigit(email[0]))
                return false;
            if (!string.IsNullOrWhiteSpace(pilot?.Email) && string.Equals(email.Substring(1), pilot.Email.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;

            // The pilot's address may have changed since: an account that can only be signed in to with that phone number
            return !account.HasPassword && !account.HasExternalLogin && account.PhoneNumberConfirmed
                   && !string.IsNullOrEmpty(account.PhoneNumber) && account.PhoneNumber[account.PhoneNumber.Length - 1] == email[0];
        }
    }
}
