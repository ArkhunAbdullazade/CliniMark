using CliniMark.Core.Models;

namespace CliniMark.Infrastructure.Services.Admin;

public enum Completeness { All, CompleteOnly, IncompleteOnly }

public enum IdentityMode { Pseudonymous, Full, None }

public enum ExportFormat { Csv, Json }

public enum LockState { Active, Idle, Stale }

public sealed class AdminOptions
{
    public const string Section = "Admin";

    // Empty locks (nothing saved) older than this are released automatically; 0 turns the sweeper off.
    public double EmptyLockReleaseHours { get; set; } = 12;

    public TimeSpan StaleAfter => TimeSpan.FromHours(EmptyLockReleaseHours > 0 ? EmptyLockReleaseHours : 12);
}

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total)
{
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

public sealed record Person(
    string Id, string? Email, string? FullName, string Role, string? Position, string? University,
    int ClinicalExperience, string? OrcidId, string? Speciality, string? BodyRegion, string? ImageModality,
    DateTime? CreatedAt, string Code)
{
    private ImageSelectionFilters? filters;

    public bool IsStudent => Role == "Medical_Student";
    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Code : FullName;
    public ImageSelectionFilters Filters => filters ??= ImageSelectionFilters.Parse(Speciality, BodyRegion, ImageModality);

    // Access to the study (ParticipantAccess). Only approved participants are offered images.
    public string AccessStatus { get; init; } = ParticipantAccess.Approved;
    public DateTime? AccessDecidedAt { get; init; }
    public string? AccessDecidedBy { get; init; }
    public ImageAccessLimit Limit { get; init; } = ImageAccessLimit.Parse(null, null, null);
    public bool HasAccess => ParticipantAccess.IsApproved(AccessStatus);
    public bool IsPending => AccessStatus == ParticipantAccess.Pending;
}

public sealed record RoleProgress(int Eligible, int Done, int InProgress, int Open);

public sealed record CategoryProgress(string Value, int Images, RoleProgress Specialist, RoleProgress Student);

public sealed record ActivityBucket(DateTime HourUtc, int Specialist, int Student);

public sealed record HistogramBin(string Label, int Count);

public sealed record PersonRef(string Id, string Name, string Role);

public sealed record OverviewStats(
    DateTime GeneratedAt,
    int TotalImages,
    RoleProgress Specialist,
    RoleProgress Student,
    int DoneByBoth,
    int Specialists,
    int Students,
    int ActiveNow,
    int StaleLocks,
    int PartialLocks,
    int SpecialistResponses,
    int StudentGroups,
    IReadOnlyDictionary<string, IReadOnlyList<CategoryProgress>> Categories,
    IReadOnlyList<ActivityBucket> Activity,
    IReadOnlyList<ActivityBucket> Signups,
    IReadOnlyList<HistogramBin> ResponseMix,
    IReadOnlyList<HistogramBin> FirstDrawSeconds,
    IReadOnlyList<HistogramBin> DrawingSeconds,
    int UnreachableSpecialistImages,
    int UnreachableStudentImages,
    IReadOnlyList<PersonRef> NothingLeft,
    int ImagesMissingUrl,
    int ImagesMissingKeywords,
    // The Overview shows specialists only (ActiveNow, NothingLeft); these are for the Students page.
    int ActiveStudents = 0,
    IReadOnlyList<PersonRef>? StudentsNothingLeft = null);

// Every list may hold several values (any of them matches); an empty list doesn't filter.
public sealed class ImageQuery
{
    public string? Search { get; set; }
    public string[] Speciality { get; set; } = [];
    public string[] Modality { get; set; } = [];
    public string[] BodyRegion { get; set; } = [];
    public string[] SpecialistStatus { get; set; } = [];
    public string[] StudentStatus { get; set; } = [];
    // One exact medical term (case and surrounding spaces ignored), as the Medical terms page links to it.
    public string? Term { get; set; }
    // Images with a specialist answer of these kinds (Answers.Outlined, NotVisible, Uncertain); with Term, answers to that term.
    public string[] Answer { get; set; } = [];
    public int Page { get; set; } = 1;

    public int ActiveFilters => new[] { Speciality, Modality, BodyRegion, SpecialistStatus, StudentStatus, Answer }.Count(list => AdminData.Clean(list).Length > 0)
        + (string.IsNullOrWhiteSpace(Search) ? 0 : 1) + (string.IsNullOrWhiteSpace(Term) ? 0 : 1);
}

/// <summary>The three term answers of the annotation platform, as the admin filters name them and as answers store them.</summary>
public static class Answers
{
    public const string Outlined = "outlined", NotVisible = "not-visible", Uncertain = "uncertain";
    public const string SaveButton = AdminData.SaveButton, NotVisibleButton = "Not Visible/Abstract", UncertainButton = "Uncertain/Skip";

    public static string? Button(string? kind) => AdminData.Normalize(kind) switch
    {
        Outlined => SaveButton,
        NotVisible => NotVisibleButton,
        Uncertain => UncertainButton,
        _ => null
    };

    public static string[] Buttons(IEnumerable<string?>? kinds) => AdminData.Clean(kinds).Select(Button).OfType<string>().ToArray();
}

/// <summary>
/// Previous and Next on the image page for the list it was opened from (the Images page with its filters, or a
/// participant's Images worked on): where the image sits in that list and its neighbours. Position 0 = not in the list.
/// </summary>
public sealed record ImageListSteps(int Position, int Count, int? PreviousId, int? NextId, int PageOfImage)
{
    public bool InList => Position > 0;

    public static ImageListSteps For(IReadOnlyList<int> order, int imageId, int pageSize)
    {
        var index = order.ToList().IndexOf(imageId);
        return new ImageListSteps(index + 1, order.Count, index > 0 ? order[index - 1] : null,
            index >= 0 && index < order.Count - 1 ? order[index + 1] : null, index < 0 ? 1 : index / pageSize + 1);
    }
}

/// <summary>The images matching the Images page's filters, counted for the top of the page.</summary>
public sealed record ImageSummary(int Total, int SpecialistDone, int SpecialistInProgress, int Removed);

/// <summary>
/// The Analysis page's settings: the number of annotated images wanted for every combination of modality, speciality
/// and body region, and which combinations to show.
/// </summary>
public sealed class AnalysisQuery
{
    public const int DefaultGoal = 10;
    public int Goal { get; set; } = DefaultGoal;
    public int MinImages { get; set; } = 1;
    public string[] Modality { get; set; } = [];
    public string[] Speciality { get; set; } = [];
    public string[] BodyRegion { get; set; } = [];
    // Also list the combinations that already reached the goal.
    public bool All { get; set; }
}

/// <summary>
/// One combination of modality, speciality and body region among the images specialists can annotate. Goal is the
/// wanted number of annotated images, capped at the images it has; Shortfall is how many it still needs.
/// </summary>
public sealed record CombinationGap(
    string Modality, string Speciality, string BodyRegion, int Images, int Done, int InProgress, int Open, int Goal,
    IReadOnlyList<PersonRef> Specialists)
{
    public int Shortfall => Math.Max(0, Goal - Done);
    public double Coverage => Goal == 0 ? 1 : Math.Min(1, Done / (double)Goal);
    public bool Behind => Shortfall > 0;
}

/// <summary>One value of one category (a modality, a speciality or a body region) across all its combinations.</summary>
public sealed record CategoryBalance(string Value, int Images, int Done, int Open, int Combinations, int CombinationsBehind, int Goal, int Shortfall)
{
    // The share of its goal reached, so a large and a small category compare fairly.
    public double Coverage => Goal == 0 ? 1 : 1 - Shortfall / (double)Goal;
    // Set by the analysis: nothing annotated yet, or under half the typical coverage of its category.
    public bool FarBehind { get; init; }
}

public sealed record AnalysisResult(
    AnalysisQuery Query, int Images, int Done, int Combinations, int CombinationsWithNone, int CombinationsBehind,
    int CombinationsNobodyCovers, int ImagesNeeded, IReadOnlyList<CombinationGap> Gaps,
    IReadOnlyDictionary<string, IReadOnlyList<CategoryBalance>> Balance);

/// <summary>
/// One combination on a participant's page: what they completed there, what is still open for them, and what others did.
/// RemainingForThem counts only images within their own selection; OpenInStudy counts every free image.
/// </summary>
public sealed record ParticipantCombination(
    string Modality, string Speciality, string BodyRegion, int Images, int DoneByThem, int InProgressByThem, int DoneByOthers,
    int RemainingForThem, int OpenInStudy, bool InTheirSelection);

public sealed record ParticipantBreakdown(bool TheirSelection, string[] Modalities, string[] Specialities, string[] BodyRegions,
    IReadOnlyList<ParticipantCombination> Rows)
{
    public int Images => Rows.Sum(row => row.Images);
    public int DoneByThem => Rows.Sum(row => row.DoneByThem);
    public int InProgressByThem => Rows.Sum(row => row.InProgressByThem);
    public int DoneByOthers => Rows.Sum(row => row.DoneByOthers);
    public int RemainingForThem => Rows.Sum(row => row.RemainingForThem);
    public int OpenInStudy => Rows.Sum(row => row.OpenInStudy);
}

/// <summary>
/// The Medical terms page: every distinct term (spelling and case ignored) among the images in the study that match the
/// category filters, with how many of its images specialists answered it on. Status narrows the list only.
/// </summary>
public sealed class TermQuery
{
    public const string NotYet = "not-annotated", Some = "some", All = "all";
    public string? Search { get; set; }
    public string[] Speciality { get; set; } = [];
    public string[] Modality { get; set; } = [];
    public string[] BodyRegion { get; set; } = [];
    public string[] Status { get; set; } = [];
    // Terms answered at least once this way (Answers.Outlined, NotVisible, Uncertain), as in the annotation platform.
    public string[] Answer { get; set; } = [];
    // A to Z unless "images" (most images first) or "left" (most images still to answer first).
    public string? Sort { get; set; }
    public int Page { get; set; } = 1;

    public int ActiveFilters => new[] { Speciality, Modality, BodyRegion, Status, Answer }.Count(list => AdminData.Clean(list).Length > 0)
        + (string.IsNullOrWhiteSpace(Search) ? 0 : 1);

    // The Status and Answer lists narrow the table only; the count at the top is before them.
    public int CategoryFilters => new[] { Speciality, Modality, BodyRegion }.Count(list => AdminData.Clean(list).Length > 0)
        + (string.IsNullOrWhiteSpace(Search) ? 0 : 1);
}

/// <summary>
/// One distinct term: the images listing it, and how many of those a specialist answered it on (Outlined, Uncertain or
/// Not visible, counting each image once: an outline wins over Not visible, which wins over Uncertain).
/// </summary>
public sealed record TermRow(string Term, int Images, int AnsweredImages, int Outlined, int NotVisible, int Uncertain)
{
    public int Left => Images - AnsweredImages;
    public string Status => AnsweredImages == 0 ? TermQuery.NotYet : AnsweredImages < Images ? TermQuery.Some : TermQuery.All;

    public bool AnsweredAs(string kind) => kind switch
    {
        Answers.Outlined => Outlined > 0,
        Answers.NotVisible => NotVisible > 0,
        Answers.Uncertain => Uncertain > 0,
        _ => false
    };
}

/// <summary>
/// The terms matching the category filters and search (before the status and answer filters), counted for the top of the
/// page, with how many terms were outlined, marked Not visible or marked Uncertain at least once.
/// </summary>
public sealed record TermSummary(int Terms, int Annotated, int FullyAnnotated, int Pairs, int AnsweredPairs, int OutlinedTerms = 0, int NotVisibleTerms = 0,
    int UncertainTerms = 0)
{
    public int NotYet => Terms - Annotated;
}

/// <summary>
/// One step of a participant's image order: its values per category (empty = any), how many images it asks for (null =
/// no count), how many they completed in it so far, the images still waiting for them there, and whether their next new
/// image comes from it.
/// </summary>
public sealed record PriorityRow(int Id, int Position, string[] Modalities, string[] Specialities, string[] BodyRegions, int? Count, int Done,
    int LeftForThem, bool InTheirSelection, bool Current)
{
    public bool Reached => Count is { } count && Done >= count;
    public int? StillToDo => Count is { } count ? Math.Max(0, count - Done) : null;
}

public sealed record ImageRow(
    int Id, string? Pmcid, string? ImageUrl, string? Speciality, string? Modality, string? BodyRegion, string? Diagnosis,
    bool SpecialistDone, bool StudentDone, PersonRef? SpecialistHolder, PersonRef? StudentHolder,
    int Keywords, int SpecialistResponses, int StudentGroups, bool Removed);

public sealed record CategoryOptions(IReadOnlyList<string> Specialities, IReadOnlyList<string> Modalities, IReadOnlyList<string> BodyRegions);

public sealed record LockHolder(string UserId, string Name, string? Email, DateTime? LockedAt);

public sealed record SpecialistAnswer(
    int Id, string? Keyword, string? Button, string? Coordinates, string? Comment, string? TechnicalProblem, long? FirstDrawMs, long? DrawingMs,
    DateTime? CreatedAt, string? AnnotatorId, string AnnotatorName, bool SetComplete, IReadOnlyList<EarlierAnswer> Earlier,
    string? OutlineCopiedFrom = null);

/// <summary>A version of a term answer that the specialist later changed on the image page, oldest first.</summary>
public sealed record EarlierAnswer(string? Button, bool HadShapes, string? Comment, DateTime? SavedAt, DateTime ReplacedAt);

public sealed record AnnotatorSet(string? UserId, string Name, int Answered, int Total, bool Complete, DateTime? LastSaveAt);

public sealed record StudentGroup(int Id, string? Label, string? Coordinates, DateTime? CreatedAt, string? AnnotatorId, string AnnotatorName);

public sealed record ImageDetail(
    MedData Image, IReadOnlyList<string> Keywords, IReadOnlyList<SpecialistAnswer> Answers,
    IReadOnlyList<AnnotatorSet> SpecialistSets, IReadOnlyList<StudentGroup> Groups,
    LockHolder? SpecialistLock, LockHolder? StudentLock, IReadOnlyList<CustomRow> Customs, IReadOnlyList<MetadataCheckRow> MetadataChecks,
    IReadOnlyList<ImageCommentRow> ImageComments);

/// <summary>A specialist's comment on the image, from the Comments panel (earlier comments were saved with a term).</summary>
public sealed record ImageCommentRow(string Text, DateTime UpdatedAt, string? AnnotatorId, string AnnotatorName);

/// <summary>A finding a specialist outlined and named themselves, beyond the image's terms.</summary>
public sealed record CustomRow(int Id, string Term, string Coordinates, DateTime CreatedAt, string? AnnotatorId, string AnnotatorName);

public sealed record MetadataCheckRow(string Field, string? ShownValue, string Verdict, string? CorrectedValue, bool IsNewValue, DateTime SavedAt, string? AnnotatorId, string AnnotatorName);

public sealed record MetadataFieldSummary(string Field, int Confirmed, int Corrected, int CannotTell);

public sealed record AddedMetadataValue(string Field, string Value, int Uses);

// PhotoImages: images whose modality a specialist corrected to Photo (MetadataCheck.Photo), whatever the spelling.
public sealed record MetadataCheckSummary(IReadOnlyList<MetadataFieldSummary> Fields, IReadOnlyList<AddedMetadataValue> AddedValues, int PhotoImages = 0);

public sealed record LockRow(
    bool Student, int ImageId, string? Speciality, string? Modality, string? BodyRegion,
    string HolderId, string HolderName, string? HolderEmail, DateTime? LockedAt, DateTime? LastSaveAt,
    int TermsSaved, int TermsTotal, LockState State)
{
    public bool HasPartialWork => !Student && TermsSaved > 0;
    public DateTime? LastActivity => LastSaveAt > LockedAt || LockedAt == null ? LastSaveAt : LockedAt;
}

public sealed record ParticipantRow(
    Person Person, int ImagesCompleted, int PartialImages, int Responses, IReadOnlyList<int> LockedImages,
    DateTime? LastActiveAt, int OpenImagesLeft, TimeSpent Time);

/// <summary>
/// One image in a participant's Images worked on list. Specialists: their term answers there by kind (Outlined, Not
/// visible, Uncertain), and Skipped when they skipped the whole case ("Skip the case"; LastSaveAt is then when they skipped).
/// </summary>
public sealed record ParticipantWork(int ImageId, string? Speciality, string? Modality, int Answered, int Total, bool Complete, bool Locked, DateTime? LastSaveAt,
    string? BodyRegion = null, int Outlined = 0, int NotVisible = 0, int Uncertain = 0, bool Skipped = false)
{
    public bool Incomplete => !Locked && !Complete && !Skipped && Answered > 0;
}

/// <summary>A specialist's saved term answers by kind, and the cases they skipped, for the top of their page.</summary>
public sealed record ParticipantAnswers(int Outlined, int NotVisible, int Uncertain, int SkippedCases)
{
    public static readonly ParticipantAnswers None = new(0, 0, 0, 0);
}

public sealed record ParticipantDetail(ParticipantRow Row, IReadOnlyList<ParticipantWork> Work, ParticipantAnswers? Answers = null);

/// <summary>
/// The filters on a participant's Images worked on list. Named with a leading w so they don't mix with the page's
/// Images by category filters (modality, speciality, bodyRegion). Empty lists don't filter.
/// </summary>
public sealed class WorkQuery
{
    public const string Locked = "locked", Complete = "complete", Incomplete = "incomplete", Skipped = "skipped";
    public string[] WSpeciality { get; set; } = [];
    public string[] WModality { get; set; } = [];
    public string[] WBodyRegion { get; set; } = [];
    public string[] WStatus { get; set; } = [];
    public string[] WAnswer { get; set; } = [];

    public int ActiveFilters => new[] { WSpeciality, WModality, WBodyRegion, WStatus, WAnswer }.Count(list => AdminData.Clean(list).Length > 0);

    public IReadOnlyList<ParticipantWork> Apply(IEnumerable<ParticipantWork> work)
    {
        string[] specialities = AdminData.Clean(WSpeciality), modalities = AdminData.Clean(WModality), bodyRegions = AdminData.Clean(WBodyRegion),
            statuses = AdminData.Clean(WStatus), answers = AdminData.Clean(WAnswer);
        return work.Where(item =>
                (specialities.Length == 0 || specialities.Contains(AdminData.Normalize(item.Speciality)))
                && (modalities.Length == 0 || modalities.Contains(AdminData.Normalize(item.Modality)))
                && (bodyRegions.Length == 0 || bodyRegions.Contains(AdminData.Normalize(item.BodyRegion)))
                && (statuses.Length == 0 || statuses.Any(status => status switch
                {
                    Locked => item.Locked,
                    Complete => item.Complete,
                    Incomplete => item.Incomplete,
                    Skipped => item.Skipped,
                    _ => false
                }))
                && (answers.Length == 0 || answers.Any(answer => answer switch
                {
                    Answers.Outlined => item.Outlined > 0,
                    Answers.NotVisible => item.NotVisible > 0,
                    Answers.Uncertain => item.Uncertain > 0,
                    _ => false
                })))
            .ToList();
    }

    /// <summary>The filters as query values, to carry them to the image page and back.</summary>
    public IEnumerable<KeyValuePair<string, string>> Pairs() =>
        new (string Key, string[] Values)[] { ("wSpeciality", WSpeciality), ("wModality", WModality), ("wBodyRegion", WBodyRegion), ("wStatus", WStatus), ("wAnswer", WAnswer) }
            .SelectMany(list => AdminData.Clean(list.Values).Select(value => new KeyValuePair<string, string>(list.Key, value)));
}

/// <summary>
/// Where an image sits in one participant's Images worked on list (with that list's filters), in the order of their page,
/// so the admin can step through what that participant did. Position counts from 1, and is 0 when the image isn't in their list.
/// </summary>
public sealed record ParticipantImageSteps(Person Person, int Position, int Count, int? PreviousId, int? NextId, bool Filtered = false)
{
    public bool InList => Position > 0;
}

public sealed class ResponseQuery
{
    public string Role { get; set; } = "specialist";
    public string? Button { get; set; }
    public string? Speciality { get; set; }
    public string? Modality { get; set; }
    public string? BodyRegion { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? AnnotatorId { get; set; }
    public string? Term { get; set; }
    public Completeness Completeness { get; set; }
    public int Page { get; set; } = 1;

    public bool IsStudent => Role == "student";
}

public sealed record ResponseRow(
    int Id, bool Student, int MedDataId, string? Term, string? Button, string? Comment, string? TechnicalProblem, bool HasGeometry,
    long? FirstDrawMs, long? DrawingMs, DateTime? CreatedAt, string? AnnotatorId, string AnnotatorName,
    bool SetComplete, string? Speciality, string? Modality);

public sealed record AdminActionRow(long Id, DateTime At, string Actor, string Action, int? MedDataId, PersonRef? Target, string? Details);

public sealed record ProblemRow(long Id, DateTime CreatedAt, string Kind, string Message, string? Term, int? MedDataId, PersonRef? Reporter,
    string? Details, DateTime? ResolvedAt, string? ResolvedBy);

public sealed record ProblemSummary(int Open, int Last24Hours);

public sealed record ReleaseResult(bool Released, string Message, int KeptResponses = 0);

public sealed class ExportOptions
{
    public Completeness Completeness { get; set; }
    public IdentityMode Identity { get; set; }
    public ExportFormat Format { get; set; }
    public bool IncludeImages { get; set; }
}

public sealed class ExportBusyException(string message = "Another export is still running. Try again in a minute.") : Exception(message);
