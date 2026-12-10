namespace CliniMark.Core.Models;
public class AnnotatedMedData
{
    public int Id { get; set; }
    
    // MetaData
    public int MedDataId { get; set; }
    public string? ImageUrl { get; set; }
    public string? ImageDescription { get; set; }
    public string? Sex { get; set; }
    public string? Age { get; set; }
    public string? SkinTone { get; set; }
    public string? BodyRegion { get; set; }
    public string? Diagnosis { get; set; }
    public string? TreatmentName { get; set; }
    public string? Speciality { get; set; }
    public string? Modality { get; set; }

    // AnnotationData
    public string? BoxCoordinates { get; set; }
    // The same annotation as a pixel mask (AnnotationMask); empty when nothing was drawn.
    public string? PixelMask { get; set; }
    public string? ExtractedKeyword { get; set; }
    public string? PressedButton { get; set; }
    public string? Timestamps { get; set; }
    public string? Comment { get; set; }
    // What went wrong technically while answering this term (image, tools, page), kept apart from clinical comments.
    public string? TechnicalProblem { get; set; }
    // The term whose outline this answer's shapes started from, when the specialist reused one instead of drawing anew:
    // the term it was drawn for when several were ticked and saved together, or the saved term chosen with "Select from
    // existing" (possibly adjusted afterwards). Empty when the shapes were drawn for this term.
    public string? OutlineCopiedFrom { get; set; }
    public DateTime? CreatedAt { get; set; }

    // UserData
    public string? Email { get; set; }
    public string? FullName { get; set; }
    public string? University { get; set; }    
    public string? Position { get; set; }
    public int ClinicalExperience { get; set; }
    public string? OrcidId { get; set; }
}