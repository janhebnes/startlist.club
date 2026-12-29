using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;

namespace FlightJournal.Web.Models
{
    /// <summary>Active pilots found by name or club, for an administrator who chooses the pilot of a user.</summary>
    public sealed class PilotSearch
    {
        private const int Limit = 20;
        private const int LongestText = 100;

        public List<Pilot> Pilots { get; private set; }

        /// <summary>There are more pilots than shown.</summary>
        public bool More { get; private set; }

        /// <summary>Every word must be in the pilot's name or the club's short name.</summary>
        public static PilotSearch Find(FlightContext flights, string text, DateTime now)
        {
            text = (text ?? "").Trim();
            if (text.Length < 2 || text.Length > LongestText)
                return new PilotSearch { Pilots = new List<Pilot>() };

            // The same rule as PilotLinkPolicy.IsActive
            var query = flights.Pilots.AsNoTracking().Include(p => p.Club).Where(p => p.ExitDate == null || p.ExitDate >= now);
            foreach (var word in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                query = query.Where(p => p.Name.Contains(word) || p.Club.ShortName.Contains(word));
            var found = query.OrderBy(p => p.Name).ThenBy(p => p.Club.ShortName).ThenBy(p => p.PilotId).Take(Limit + 1).ToList();
            return new PilotSearch { Pilots = found.Take(Limit).ToList(), More = found.Count > Limit };
        }
    }

    /// <summary>An account that is linked to a pilot.</summary>
    public sealed class PilotAccount
    {
        public string Id { get; set; }
        public string UserName { get; set; }
        public bool SignsInBySms { get; set; }
    }

    /// <summary>The choice of pilot on the pages for creating and editing a user.</summary>
    public sealed class PilotChoiceViewModel
    {
        /// <summary>The chosen pilot; empty for none. The same as <see cref="LinkedPilotId"/> when nothing was changed.</summary>
        public string PilotId { get; set; }

        /// <summary>The link when the page was opened, exactly as stored. Posted back, so that a change by others is seen.</summary>
        public string LinkedPilotId { get; set; }
        public string SearchText { get; set; }

        public PilotDetails Chosen { get; set; }

        /// <summary>Also a former member. Null when no pilot is linked, and when the linked one was deleted.</summary>
        public PilotDetails Linked { get; set; }

        /// <summary>The address of the account isn't the pilot's. A warning only.</summary>
        public bool AddressDiffers { get; set; }

        /// <summary>Choosing a pilot fills in the address, unless the administrator has typed one.</summary>
        public bool FillsAddress { get; set; }
    }

    /// <summary>One pilot as shown to an administrator.</summary>
    public sealed class PilotDetails
    {
        public int Id { get; private set; }

        /// <summary>With the member number, as on the flight page.</summary>
        public string Name { get; private set; }
        public string Club { get; private set; }

        /// <summary>As in the list of the search.</summary>
        public string Label => Name + ", " + Club;
        public string Email { get; private set; }
        public DateTime? ExitDate { get; private set; }
        public bool IsActive { get; private set; }

        /// <summary>The accounts linked to the pilot.</summary>
        public List<PilotAccount> Accounts { get; private set; }

        /// <summary>Null when the pilot doesn't exist. A former member is found too.</summary>
        /// <param name="exceptAccount">An account that is left out of <see cref="Accounts"/>.</param>
        public static PilotDetails Find(FlightContext flights, ApplicationDbContext accounts, string pilotId, DateTime now, string exceptAccount = null)
        {
            var pilot = FindPilot(flights, pilotId);
            if (pilot == null)
                return null;

            var link = pilot.PilotId.ToString(CultureInfo.InvariantCulture);
            return new PilotDetails
            {
                Id = pilot.PilotId,
                Name = pilot.ToString(false),
                Club = pilot.Club?.ShortName,
                Email = pilot.Email,
                ExitDate = pilot.ExitDate,
                IsActive = PilotLinkPolicy.IsActive(pilot, now),
                Accounts = accounts.Users.AsNoTracking().Include(u => u.Logins).Where(u => u.BoundToPilotId == link && u.Id != exceptAccount)
                    .OrderBy(u => u.UserName).ToList()
                    .Select(u => new PilotAccount { Id = u.Id, UserName = u.UserName, SignsInBySms = SmsAccount.Is(u) }).ToList()
            };
        }

        public static Pilot FindPilot(FlightContext flights, string pilotId)
        {
            return int.TryParse(pilotId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                ? flights.Pilots.AsNoTracking().Include(p => p.Club).SingleOrDefault(p => p.PilotId == id)
                : null;
        }
    }
}
