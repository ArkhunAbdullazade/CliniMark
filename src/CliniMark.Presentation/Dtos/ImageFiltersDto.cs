using System.ComponentModel.DataAnnotations;

namespace CliniMark.Presentation.Dtos;

// Image modality and speciality are required (speciality since 2026-11-23). Body region is optional: an empty list
// includes all of its options. Accounts saved before speciality was required may still have none, which matches every
// speciality until they next save their filters.
public class ImageFiltersDto : IValidatableObject
{
    public const string ModalityRequired = "Select at least one image modality.";
    public const string SpecialityRequired = "Select at least one speciality.";

    public string[]? Speciality { get; set; }

    public string[]? BodyRegion { get; set; }

    public string[]? ImageModality { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var missing = new List<ValidationResult>();
        if (ImageModality is null || ImageModality.All(string.IsNullOrWhiteSpace)) missing.Add(new ValidationResult(ModalityRequired));
        if (Speciality is null || Speciality.All(string.IsNullOrWhiteSpace)) missing.Add(new ValidationResult(SpecialityRequired));
        if (missing.Count > 0)
        {
            foreach (var result in missing) yield return result;
            yield break;
        }
        foreach (var (values, allowed, member, label) in new[]
        {
            (Speciality, ImageFilterOptions.Specialities, nameof(Speciality), "speciality"),
            (BodyRegion, ImageFilterOptions.BodyRegions, nameof(BodyRegion), "body region"),
            (ImageModality, ImageFilterOptions.ImageModalities, nameof(ImageModality), "image modality")
        })
        {
            if (values is null || values.Length == 0)
            {
                continue;
            }
            if (values.Any(value => string.IsNullOrWhiteSpace(value) || !allowed.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase)))
            {
                yield return new ValidationResult($"Choose a {label} from the list.", [member]);
            }
        }
    }

    public static string JoinSelection(IEnumerable<string>? values) => string.Join(",", (values ?? [])
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Select(value => value.Trim().ToLowerInvariant()).Distinct(StringComparer.OrdinalIgnoreCase));
}

// Display labels of the CliniMark datasets (app_labels/label_vocabulary.csv, app-labels-1.1.0,
// scope "annotation"), chosen by the researcher on 2026-11-02. Image data stores these exact texts; matching ignores
// case and surrounding spaces. Keep these lists equal to the vocabulary: an image whose value is missing here can't be
// chosen by anyone. "Clinical photographs" (NEJM only) is added to ImageModalities when NEJM data enters the app.
// Retired on 2026-12-30 at the researcher's request (not part of the research): the speciality Obstetrics/Gynecology and
// the body region Whole Body. Their images were removed from the study (deployment/data-2026-12-30-retire-categories.sql),
// so nobody can choose them, be given them, or name them in the label check.
public static class ImageFilterOptions
{
    public static readonly string[] Specialities =
    [
        "Cardiology", "Dentistry", "Dermatology", "Emergency/Critical Care", "Endocrinology",
        "Gastroenterology/Hepatology", "Hematology", "Immunology/Allergies", "Infectious diseases", "Neurology/Neurosurgery",
        "Oncology", "Ophthalmology", "Orthopedics", "Otorhinolaryngology",
        "Pediatrics", "Pulmonology", "Surgery", "Urology/Nephrology", "Vascular diseases", "Unknown"
    ];

    public static readonly string[] BodyRegions =
    [
        "Abdomen", "Brain", "Breast", "Chest and Thorax", "Eye orbit", "Head and Neck", "Lower extremity", "Pelvis",
        "Skin and Soft tissue", "Spine", "Upper Extremity", "Vascular", "Unknown"
    ];

    public static readonly string[] ImageModalities =
        ["Angiography", "CT", "Endoscopy", "Fundoscopy", "Microscopy", "MRI", "Ultrasound", "X-ray"];

    /// <summary>Stored values ("x-ray,ct") as the lists write them, A to Z ("CT, X-ray"); <paramref name="none"/> when empty.</summary>
    public static string Labels(string? stored, string[] options, string none = "Any")
    {
        var values = (stored ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return values.Length == 0 ? none : string.Join(", ", values.Select(value =>
                options.FirstOrDefault(option => string.Equals(option, value, StringComparison.OrdinalIgnoreCase)) ?? value)
            .Order(StringComparer.OrdinalIgnoreCase));
    }
}
