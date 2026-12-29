using FlightJournal.Web.Translations;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Web.Mvc;

namespace FlightJournal.Web.Models
{
    public class RoleViewModel
    {
        public string Id { get; set; }
        [Required(AllowEmptyStrings = false)]
        [Display(Name = "RoleName")]
        public string Name { get; set; }
    }

    /// <summary>A user created by an administrator. The public registration has its own model, without pilot and roles.</summary>
    public class CreateUserViewModel
    {
        /// <summary>The pilot chosen from the list, if any.</summary>
        public string PilotId { get; set; }

        /// <summary>The text in the search field. Never shown as HTML.</summary>
        [AllowHtml]
        public string PilotSearch { get; set; }

        [Required]
        [EmailAddress]
        [LocalizedDisplayName("Email")]
        public string Email { get; set; }

        [Required]
        [StringLength(100, ErrorMessage = "The {0} must be at least {2} characters long.", MinimumLength = 4)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [System.ComponentModel.DataAnnotations.Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; }

        public string[] SelectedRole { get; set; }

        // Shown only, never posted

        public PilotChoiceViewModel Pilot { get; set; }
        public IEnumerable<SelectListItem> RolesList { get; set; }

        /// <summary>The page is shown again after a refused save.</summary>
        public bool NotSaved { get; set; }

        /// <summary>The account that already has the address.</summary>
        public string ExistingAccountId { get; set; }
    }

    public class EditUserViewModel
    {
        public string Id { get; set; }

        [Required(AllowEmptyStrings = false)]
        [LocalizedDisplayName("Email")]
        [EmailAddress]
        public string Email { get; set; }

        [LocalizedDisplayName("Email confirmed")]
        public bool EmailConfirmed { get; set; }

        /// <summary>The chosen pilot, and the link when the page was opened.</summary>
        public string PilotId { get; set; }
        public string LinkedPilotId { get; set; }

        /// <summary>The text in the search field. Never shown as HTML.</summary>
        [AllowHtml]
        public string PilotSearch { get; set; }

        // Shown only, never posted

        [LocalizedDisplayName("Pilot")]
        public PilotChoiceViewModel Pilot { get; set; }

        /// <summary>The stored roles that work in the linked pilot's club.</summary>
        public List<string> WorkingRoles { get; set; }

        [LocalizedDisplayName("Roles")]
        public IEnumerable<SelectListItem> RolesList { get; set; }

        [LocalizedDisplayName("User name")]
        public string UserName { get; set; }

        /// <summary>An SMS account: everything is shown, but only roles can be changed, and only removed.</summary>
        public bool SignsInBySms { get; set; }
    }
}