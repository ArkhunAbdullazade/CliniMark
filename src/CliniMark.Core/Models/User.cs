using Microsoft.AspNetCore.Identity;

namespace CliniMark.Core.Models;
public class User : IdentityUser
{
    public string? FullName { get; set; }
    public string? University { get; set; }
    public string? Position { get; set; }
    public string? Speciality { get; set; }
    public string? BodyRegion { get; set; }
    public string? ImageModality { get; set; }
    public int ClinicalExperience { get; set; }
    public string? OrcidId { get; set; }
    public DateTime? CreatedAt { get; set; }
    // When they first watched the tutorial to the end. Empty means it opens by itself on their next annotation page.
    public DateTime? TutorialWatchedAt { get; set; }

    // Access to the study (ParticipantAccess). A new registration waits for the study team; everyone who had an account
    // before approvals began was approved by the migration that added this.
    public string AccessStatus { get; set; } = ParticipantAccess.Pending;
    public DateTime? AccessDecidedAt { get; set; }
    // The admin account that decided, by id.
    public string? AccessDecidedBy { get; set; }
    // The images the study team allows, stored like the filters above (lower case, comma-separated). An empty list
    // allows every value of its category, so accounts with none of these choose freely, as before approvals began.
    public string? AllowedSpeciality { get; set; }
    public string? AllowedBodyRegion { get; set; }
    public string? AllowedModality { get; set; }
}