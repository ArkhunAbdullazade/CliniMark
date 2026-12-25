namespace CliniMark.Core.Models;

/// <summary>
/// Whether a participant may annotate. A registration waits until the study team approves it (and chooses which images
/// the person may annotate) or rejects it. Until then the person can sign in but sees only a waiting page.
/// </summary>
public static class ParticipantAccess
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    // Removed by the study team: the account is closed and hidden from the admin panel, but kept (not erased), so the
    // export codes of everyone who signed up after them stay the same.
    public const string Removed = "removed";

    public static bool IsApproved(string? status) => status == Approved;
}

/// <summary>
/// The study team's limit on a participant's images. Each category with values in the limit is closed to anything
/// else: a participant may narrow their filters within it but never widen them. An empty category is not limited.
/// </summary>
public sealed record ImageAccessLimit(string[] Specialities, string[] BodyRegions, string[] Modalities)
{
    public static ImageAccessLimit For(User user) => Parse(user.AllowedSpeciality, user.AllowedBodyRegion, user.AllowedModality);

    public static ImageAccessLimit Parse(string? speciality, string? bodyRegion, string? modality)
    {
        var parsed = ImageSelectionFilters.Parse(speciality, bodyRegion, modality);
        return new ImageAccessLimit(parsed.Specialities, parsed.BodyRegions, parsed.Modalities);
    }

    public bool IsNone => Specialities.Length == 0 && BodyRegions.Length == 0 && Modalities.Length == 0;

    /// <summary>
    /// The filters to store for a choice: each list must stay within the limit, and an empty list takes the whole limit
    /// (an empty list would otherwise mean "all"). Returns null when a chosen value is outside the limit.
    /// </summary>
    public (string Speciality, string BodyRegion, string Modality)? Narrow(string? speciality, string? bodyRegion, string? modality)
    {
        var chosen = ImageSelectionFilters.Parse(speciality, bodyRegion, modality);
        var narrowed = (Within(chosen.Specialities, Specialities), Within(chosen.BodyRegions, BodyRegions), Within(chosen.Modalities, Modalities));
        return narrowed is (string s, string b, string m) ? (s, b, m) : null;
    }

    /// <summary>Whether a category's option may be offered to the participant.</summary>
    public bool Allows(string category, string option)
    {
        var limit = category switch
        {
            nameof(User.Speciality) => Specialities,
            nameof(User.BodyRegion) => BodyRegions,
            _ => Modalities
        };
        return limit.Length == 0 || limit.Contains(option.Trim().ToLowerInvariant());
    }

    private static string? Within(string[] chosen, string[] limit)
    {
        if (limit.Length == 0) return string.Join(",", chosen);
        if (chosen.Length == 0) return string.Join(",", limit);
        return chosen.All(limit.Contains) ? string.Join(",", chosen) : null;
    }
}
