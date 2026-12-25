namespace CliniMark.Core.Models;

/// <summary>
/// One step of the order the study team set for a participant's images. Each new image comes from the first step that
/// still has an image for them within their own selection; after the last step they continue with the rest of their
/// selection as usual. A blank value matches any value of that category. Values are stored lower case, as the filters are.
/// </summary>
public class ParticipantPriority
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    // 1 for the first step. Steps are renumbered whenever one is added, moved or removed.
    public int Position { get; set; }
    public string? Modality { get; set; }
    public string? Speciality { get; set; }
    public string? BodyRegion { get; set; }
    public DateTime CreatedAt { get; set; }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
}
