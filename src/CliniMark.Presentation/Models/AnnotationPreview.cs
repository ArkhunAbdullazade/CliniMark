namespace CliniMark.Presentation.Models;

/// <summary>
/// The study team's read-only view of a specialist's annotation page (Admin/Participants/Preview). The page is the real
/// one (Views/Home/Professional.cshtml); previewMode.js sends its two reads to the admin's copies (AnnotationsUrl,
/// ProgressUrl) and blocks everything that would save. <paramref name="Held"/>: the image is the one they hold now,
/// rather than the one they would be given next.
/// </summary>
public sealed record AnnotationPreview(string UserId, string Name, bool Held, string BackUrl, string AnnotationsUrl, string ProgressUrl);
