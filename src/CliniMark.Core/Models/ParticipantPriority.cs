namespace CliniMark.Core.Models;

/// <summary>
/// One step of the order the study team set for a participant's images, such as "200 brain MRIs". Each new image comes
/// from the first step that still has an image for them within their own selection and hasn't reached its count yet;
/// after the last step they continue with the rest of their selection as usual. Each category holds any number of values
/// (stored lower case and comma separated, as the participants' own filters are); a blank category matches any value.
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
    // How many images they should complete in this step before moving on; null keeps the step until nothing is left in it.
    public int? Count { get; set; }
    // Only images completed from this moment on count towards the step.
    public DateTime CreatedAt { get; set; }

    public string[] Modalities => Values(Modality);
    public string[] Specialities => Values(Speciality);
    public string[] BodyRegions => Values(BodyRegion);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    /// <summary>The values as stored: lower case, without repeats, in alphabetical order, comma separated; null when none.</summary>
    public static string? Join(IEnumerable<string?>? values)
    {
        var cleaned = (values ?? []).SelectMany(value => Values(value)).Distinct().Order(StringComparer.Ordinal).ToList();
        return cleaned.Count == 0 ? null : string.Join(",", cleaned);
    }

    public static string[] Values(string? stored) => (stored ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(value => value.ToLowerInvariant()).Where(value => value.Length > 0).Distinct().ToArray();

    public bool Fits(string? modality, string? speciality, string? bodyRegion) =>
        Allows(Modalities, modality) && Allows(Specialities, speciality) && Allows(BodyRegions, bodyRegion);

    private static bool Allows(string[] chosen, string? value) => chosen.Length == 0 || chosen.Contains(value?.Trim().ToLowerInvariant() ?? string.Empty);

    /// <summary>
    /// How many completed images count towards each step, by step id. Images are taken in the order they were completed;
    /// each counts once, towards the first step (in order) that it fits, that existed when it was completed and that
    /// hadn't reached its count yet. So an image never counts twice, and work done before a step was added never fills it.
    /// </summary>
    public static Dictionary<int, int> Credit(IReadOnlyList<ParticipantPriority> stepsInOrder, IEnumerable<CompletedImage> completed)
    {
        var done = stepsInOrder.ToDictionary(step => step.Id, _ => 0);
        foreach (var image in completed.OrderBy(image => image.CompletedAt))
        {
            var step = stepsInOrder.FirstOrDefault(step => image.CompletedAt >= step.CreatedAt
                && (step.Count is not { } count || done[step.Id] < count) && step.Fits(image.Modality, image.Speciality, image.BodyRegion));
            if (step != null) done[step.Id]++;
        }
        return done;
    }

    public bool Reached(IReadOnlyDictionary<int, int> credit) => Count is { } count && credit.GetValueOrDefault(Id) >= count;
}

/// <summary>An image a participant completed, with its categories and when they completed it.</summary>
public readonly record struct CompletedImage(int Id, string? Modality, string? Speciality, string? BodyRegion, DateTime CompletedAt);
