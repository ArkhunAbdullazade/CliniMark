using CliniMark.Core.Models;

namespace CliniMark.Core.Repositories;

public interface IMedDataRepository
{
    Task<(MedData? MedData, string Counter)> GetNthMedDataBySpecialityAndPositionAsync(
        string? speciality,
        string? position,
        string? bodyRegion,
        string? imageModality,
        string userId);

    Task<IEnumerable<string?>> GetKeywordsByMedDataIdAsync(int id);
    Task<bool> UpdateLock(int medDataId, string keywordStates, bool isAnnotationStarted, bool isStudent, string userId);
    Task ReleaseAssignmentsAsync(string userId, bool isStudent);
    // alsoFor: other terms of the image that get the same outline, saved with it in one go (each its own answer).
    Task<AnnotationSaveResult> SaveProfessionalAsync(User user, AnnotatedMedData annotation, IReadOnlyList<string>? alsoFor = null);
    Task<AnnotationSaveResult> CorrectProfessionalAsync(User user, AnnotatedMedData annotation, IReadOnlyList<string>? alsoFor = null);
    Task<AnnotationSaveResult> SaveImageCommentAsync(User user, int medDataId, string? text);
    Task<ImageComment?> GetImageCommentAsync(int medDataId, string userId);
    Task<AnnotationSaveResult> CompleteProfessionalAsync(int medDataId, User user);
    Task<AnnotationSaveResult> SkipImageAsync(int medDataId, User user);
    Task<AnnotationSaveResult> SaveStudentAsync(User user, IReadOnlyList<AnnotatedByStudentsMedData> annotations);
    Task<IReadOnlyList<AnnotatedMedData>?> GetProfessionalAnnotationsAsync(int medDataId, User user);
    Task<bool> RefreshAssignmentAsync(int medDataId, string userId, bool isStudent);
    Task<int> CountAvailableAsync(ImageSelectionFilters filters, bool isStudent, string userId);

    /// <summary>
    /// For a specialist's Progress window: how many images are still open to them in their selection (as
    /// <see cref="CountAvailableAsync"/>), and the terms on those images that no specialist has answered yet, one entry
    /// per image and term (the term in lower case).
    /// </summary>
    Task<(int Images, IReadOnlyList<(int ImageId, string Term)> OpenTerms)> RemainingForAsync(ImageSelectionFilters filters, string userId);

    /// <summary>
    /// For the study team's read-only preview of a specialist's annotation page: the image they hold now, or else the
    /// image they would be given next (Held false). Writes nothing.
    /// </summary>
    Task<(MedData? Image, bool Held)> PeekProfessionalImageAsync(User user);
    Task<IReadOnlyList<(string Modality, int Available)>> CountAvailableByModalityAsync(ImageSelectionFilters filters, bool isStudent, string userId);
    Task<int> CountCompletedByAsync(User user, bool isStudent);
    Task AddProblemReportAsync(ProblemReport report);
    Task<(AnnotationSaveResult Result, int? Id)> SaveCustomAnnotationAsync(User user, int medDataId, string? term, string? coordinates);
    Task<AnnotationSaveResult> DeleteCustomAnnotationAsync(User user, int customAnnotationId);
    Task<IReadOnlyList<CustomAnnotation>?> GetCustomAnnotationsAsync(int medDataId, User user);
    Task<AnnotationSaveResult> SaveMetadataChecksAsync(User user, int medDataId, IReadOnlyList<MetadataAnswer> answers);
    Task<IReadOnlyList<MetadataCheck>?> GetMetadataChecksAsync(int medDataId, User user);
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAddedMetadataValuesAsync();
}
