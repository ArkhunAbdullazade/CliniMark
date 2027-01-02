using System.Text.Json;
using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Core.Services;
using CliniMark.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CliniMark.Infrastructure.Repositories;

public class MedDataRepository : IMedDataRepository
{
    // Also shown when the study team released the lock from the admin panel while the page was open.
    private const string NoLongerAssigned = "This image is no longer assigned to you (the study team may have released it). Reload the page to continue.";
    private readonly MedDataDbContext context;

    public MedDataRepository(MedDataDbContext context) => this.context = context;

    public async Task<(MedData? MedData, string Counter)> GetNthMedDataBySpecialityAndPositionAsync(
        string? speciality, string? position, string? bodyRegion, string? imageModality, string userId)
    {
        var filters = ImageSelectionFilters.Parse(speciality, bodyRegion, imageModality);
        if (!filters.HasSelection || string.IsNullOrWhiteSpace(userId))
            return (null, "0/0");

        var isStudent = string.Equals(position, "medical student", StringComparison.OrdinalIgnoreCase);
        await using var transaction = await BeginWorkflowAsync();
        var matching = InStudy(filters, isStudent);

        var total = await matching.CountAsync();
        var completed = await matching.CountAsync(image => isStudent ? image.IsAnnotatedByStudent : image.IsAnnotated);
        var counter = $"{completed}/{total}";
        var eligible = matching.Where(image => isStudent ? !image.IsAnnotatedByStudent : !image.IsAnnotated);
        var existingLocks = await context.MedDatas.Where(image => isStudent
                ? image.LockedByStudentUserId == userId : image.LockedByUserId == userId)
            .OrderBy(image => image.Id).ToListAsync();
        var matchingIds = new HashSet<int>();
        if (existingLocks.Count > 0)
        {
            var lockedIds = existingLocks.Select(image => image.Id).ToArray();
            matchingIds = (await eligible.Where(image => lockedIds.Contains(image.Id))
                .Select(image => image.Id).ToListAsync()).ToHashSet();
        }
        var ownerEmail = isStudent ? null : await context.Users.Where(user => user.Id == userId)
            .Select(user => user.Email).SingleOrDefaultAsync();
        MedData? assigned = null;
        foreach (var image in existingLocks)
        {
            if (assigned == null && matchingIds.Contains(image.Id))
                assigned = image;
            else if (isStudent)
                ClearStudentLock(image);
            else
            {
                // Keep partial work reserved for its author, even while other filters are selected.
                if (!await HasProfessionalResponsesAsync(image.Id, ownerEmail))
                    ClearProfessionalLock(image);
            }
        }

        // An image someone skipped stays open for everyone else, but is never offered to them again.
        var free = eligible.Where(image => isStudent
            ? image.LockedByStudentUserId == null
            : image.LockedByUserId == null && !context.ImageSkips.Any(skip => skip.MedDataId == image.Id && skip.UserId == userId));
        assigned ??= await NextFreeAsync(free, userId, isStudent, ownerEmail);
        if (assigned != null)
        {
            // Every page load by the holder refreshes the lock time, so only abandoned locks look idle.
            if (isStudent)
            {
                assigned.LockedByStudentUserId = userId;
                assigned.StudentLockedAt = DateTime.UtcNow;
            }
            else
            {
                assigned.LockedByUserId = userId;
                assigned.LockedAt = DateTime.UtcNow;
                assigned.KeywordStates = await BuildKeywordStatesAsync(assigned.Id, ownerEmail);
            }
        }
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return (assigned, counter);
    }

    /// <summary>
    /// The next image for someone holding none: the order the study team set for this participant comes first, step by
    /// step, always within their own selection (a step with a count is passed over once they have completed that many
    /// images in it); then the lowest free image. Shared by the assignment and the admin's read-only preview.
    /// </summary>
    private async Task<MedData?> NextFreeAsync(IQueryable<MedData> free, string userId, bool isStudent, string? ownerEmail)
    {
        var steps = await context.ParticipantPriorities.AsNoTracking().Where(priority => priority.UserId == userId)
            .OrderBy(priority => priority.Position).ThenBy(priority => priority.Id).ToListAsync();
        var credit = steps.Any(step => step.Count != null)
            ? ParticipantPriority.Credit(steps, await ImageOrderProgress.CompletedAsync(context, isStudent
                ? await context.Users.Where(user => user.Id == userId).Select(user => user.Email).SingleOrDefaultAsync()
                : ownerEmail, isStudent))
            : [];
        foreach (var step in steps.Where(step => !step.Reached(credit)))
        {
            var found = await MatchingStep(free, step).OrderBy(image => image.Id).FirstOrDefaultAsync();
            if (found != null) return found;
        }
        return await free.OrderBy(image => image.Id).FirstOrDefaultAsync();
    }

    /// <summary>
    /// For the study team's read-only preview of a specialist's annotation page: the image they hold now (the one their
    /// page would show), or else the image they would be given next. Nothing is written: no lock is taken or refreshed.
    /// </summary>
    public async Task<(MedData? Image, bool Held)> PeekProfessionalImageAsync(User user)
    {
        var filters = UserFilters(user);
        if (!filters.HasSelection) return (null, false);
        var eligible = InStudy(filters, false).AsNoTracking().Where(image => !image.IsAnnotated);
        var held = await eligible.Where(image => image.LockedByUserId == user.Id).OrderBy(image => image.Id).FirstOrDefaultAsync();
        if (held != null) return (held, true);
        var free = eligible.Where(image => image.LockedByUserId == null
            && !context.ImageSkips.Any(skip => skip.MedDataId == image.Id && skip.UserId == user.Id));
        var next = await NextFreeAsync(free, user.Id, false, user.Email);
        if (next != null) next.KeywordStates = await BuildKeywordStatesAsync(next.Id, user.Email);
        return (next, false);
    }

    // The images a selection covers for a role: in the study, with a link, and (for specialists) at least one term.
    private IQueryable<MedData> InStudy(ImageSelectionFilters filters, bool isStudent)
    {
        var matching = ApplyFilters(context.MedDatas, filters)
            .Where(image => image.ExcludedAt == null && image.ImageUrl != null && image.ImageUrl.Trim() != "");
        return isStudent ? matching
            : matching.Where(image => image.MedDataKeywords!.Any(keyword => keyword.Keyword != null && keyword.Keyword.Trim() != ""));
    }

    // Shown live on the Filters page: images this person could still be given with a selection (not yet completed for
    // their role, free or already theirs, and not skipped by them).
    public Task<int> CountAvailableAsync(ImageSelectionFilters filters, bool isStudent, string userId) =>
        !filters.HasSelection ? Task.FromResult(0) : Available(filters, isStudent, userId).CountAsync();

    /// <summary>
    /// The same images as <see cref="CountAvailableAsync"/>, counted per image modality, for the study team deciding
    /// which images a new participant may annotate. Modalities are listed as the dataset writes them, largest first.
    /// </summary>
    public async Task<IReadOnlyList<(string Modality, int Available)>> CountAvailableByModalityAsync(ImageSelectionFilters filters, bool isStudent, string userId)
    {
        if (!filters.HasSelection) return [];
        var counts = await Available(filters, isStudent, userId).GroupBy(image => image.Modality!.Trim())
            .Select(group => new { Modality = group.Key, Count = group.Count() }).ToListAsync();
        return counts.OrderByDescending(item => item.Count).ThenBy(item => item.Modality, StringComparer.OrdinalIgnoreCase)
            .Select(item => (item.Modality, item.Count)).ToList();
    }

    public async Task<(int Images, IReadOnlyList<(int ImageId, string Term)> OpenTerms)> RemainingForAsync(ImageSelectionFilters filters, string userId)
    {
        if (!filters.HasSelection) return (0, []);
        var available = Available(filters, false, userId);
        var images = await available.CountAsync();
        var terms = await (from keyword in context.MedDataKeywords.AsNoTracking()
                           join image in available on keyword.MedDataId equals image.Id
                           where keyword.Keyword != null && keyword.Keyword.Trim() != ""
                           select new { keyword.MedDataId, keyword.Keyword }).ToListAsync();
        // An image still open may hold answers already (the person's own image in progress, or work left by someone).
        var answered = (await (from answer in context.AnnotatedMedDatas.AsNoTracking()
                               join image in available on answer.MedDataId equals image.Id
                               where answer.ExtractedKeyword != null
                               select new { answer.MedDataId, answer.ExtractedKeyword }).ToListAsync())
            .Select(answer => (answer.MedDataId, TermKey(answer.ExtractedKeyword))).ToHashSet();
        var open = terms.Select(term => (ImageId: term.MedDataId, Term: TermKey(term.Keyword))).Distinct()
            .Where(term => !answered.Contains((term.ImageId, term.Term))).ToList();
        return (images, open);
    }

    private static string TermKey(string? term) => term?.Trim().ToLowerInvariant() ?? "";

    private IQueryable<MedData> Available(ImageSelectionFilters filters, bool isStudent, string userId) => isStudent
        ? InStudy(filters, true).Where(image => !image.IsAnnotatedByStudent && (image.LockedByStudentUserId == null || image.LockedByStudentUserId == userId))
        : InStudy(filters, false).Where(image => !image.IsAnnotated && (image.LockedByUserId == null || image.LockedByUserId == userId)
            && !context.ImageSkips.Any(skip => skip.MedDataId == image.Id && skip.UserId == userId));

    // For the end-of-series screen: images in the person's current selection that they themselves completed.
    public Task<int> CountCompletedByAsync(User user, bool isStudent)
    {
        var filters = UserFilters(user);
        if (!filters.HasSelection || string.IsNullOrWhiteSpace(user.Email)) return Task.FromResult(0);
        var email = user.Email;
        return isStudent
            ? InStudy(filters, true).CountAsync(image => image.IsAnnotatedByStudent
                && context.AnnotatedByStudentsMedDatas.Any(group => group.MedDataId == image.Id && group.Email == email))
            : InStudy(filters, false).CountAsync(image => image.IsAnnotated
                && context.AnnotatedMedDatas.Any(answer => answer.MedDataId == image.Id && answer.Email == email));
    }

    public async Task<IEnumerable<string?>> GetKeywordsByMedDataIdAsync(int id) =>
        (await KeywordListAsync(id)).Cast<string?>();

    /// <summary>
    /// Saves a specialist's answer for one term. With <paramref name="alsoFor"/> (an outline only), the same shapes are
    /// saved for those other terms of the image too, in the same transaction: each gets its own answer with no timings,
    /// no comment or problem report, and OutlineCopiedFrom naming the term they were drawn for. Either every term is saved
    /// or none is, and a term that already has a different answer stops the whole save.
    /// </summary>
    public async Task<AnnotationSaveResult> SaveProfessionalAsync(User user, AnnotatedMedData annotation, IReadOnlyList<string>? alsoFor = null)
    {
        if (CheckAnswer(user, annotation, out var keyword) is { } invalid) return invalid;
        var (others, refused) = OtherTerms(annotation, keyword, alsoFor);
        if (refused != null) return refused;

        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(annotation.MedDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return Failure("This image does not match your selected filters.", true);
        var keywords = await KeywordListAsync(source.Id);
        if (!keywords.Contains(keyword))
            return Failure("This term does not belong to the selected image.");
        if (others.Any(term => !keywords.Contains(term)) || (annotation.OutlineCopiedFrom is { } from && !keywords.Contains(from)))
            return Failure("This term does not belong to the selected image.");
        var existing = await context.AnnotatedMedDatas.Where(item => item.MedDataId == source.Id
                && item.Email == user.Email && item.ExtractedKeyword == keyword)
            .OrderBy(item => item.Id).ToListAsync();

        if (source.IsAnnotated || source.LockedByUserId != user.Id)
        {
            if (source.IsAnnotated && existing.Any(item => SameResponse(item, annotation)))
                return new(true);
            return Failure(NoLongerAssigned, true);
        }
        if (existing.Count > 0)
        {
            if (existing.Any(item => SameResponse(item, annotation)))
                return new(true);
            return Failure("This term already has a saved response. Reload to see the saved work; it was not overwritten.", true);
        }
        if (await FirstAnsweredAsync(source.Id, user.Email!, others) is { } taken)
            return Failure($"{taken} already has a saved answer, so nothing was saved. Reload to see your saved work.", true);

        if (annotation.PressedButton == "Save and Next Term" &&
            !await DimensionsAgreeAsync(source.Id, [annotation.BoxCoordinates!]))
            return Failure("The image dimensions differ from earlier annotations. Stop and ask the research administrator to check the source image.", true);

        var now = DateTime.UtcNow;
        annotation.ExtractedKeyword = keyword;
        annotation.CreatedAt = now;
        CopySourceAndResearcher(source, user, annotation);
        await context.AnnotatedMedDatas.AddAsync(annotation);
        await AddCopiesAsync(source, user, annotation, keyword, others, now);
        await context.SaveChangesAsync();
        source.KeywordStates = await BuildKeywordStatesAsync(source.Id, user.Email);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    /// <summary>
    /// Changes a term the specialist already answered on this image, while it is still theirs (before Next Image). The
    /// answer row takes the new response, shapes and comment, so every count and export uses the corrected answer, and
    /// the version it replaces is kept in AnswerRevisions. The term's timings, save time and technical note stay as
    /// first saved. Sending the same change again (a retry) changes nothing. With <paramref name="alsoFor"/> (an outline
    /// only), the outline is also saved for those unanswered terms, as in <see cref="SaveProfessionalAsync"/>, even when the
    /// term itself is left as it was.
    /// </summary>
    public async Task<AnnotationSaveResult> CorrectProfessionalAsync(User user, AnnotatedMedData annotation, IReadOnlyList<string>? alsoFor = null)
    {
        if (CheckAnswer(user, annotation, out var keyword) is { } invalid) return invalid;
        var (others, refused) = OtherTerms(annotation, keyword, alsoFor);
        if (refused != null) return refused;

        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(annotation.MedDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return Failure("This image does not match your selected filters.", true);
        var keywords = await KeywordListAsync(source.Id);
        if (!keywords.Contains(keyword) || others.Any(term => !keywords.Contains(term))
            || (annotation.OutlineCopiedFrom is { } from && !keywords.Contains(from)))
            return Failure("This term does not belong to the selected image.");
        var answer = await context.AnnotatedMedDatas.Where(item => item.MedDataId == source.Id
                && item.Email == user.Email && item.ExtractedKeyword == keyword)
            .OrderByDescending(item => item.Id).FirstOrDefaultAsync();
        var unchanged = answer != null && SameCorrection(answer, annotation);
        if (unchanged && await CopiesInPlaceAsync(source.Id, user.Email!, annotation, others))
            return new(true);
        if (source.IsAnnotated || source.LockedByUserId != user.Id)
            return Failure(NoLongerAssigned, true);
        if (answer == null)
            return Failure("This term has no saved answer to change. Reload the page to see your saved work.", true);
        if (await FirstAnsweredAsync(source.Id, user.Email!, others) is { } taken)
            return Failure($"{taken} already has a saved answer, so nothing was saved. Reload to see your saved work.", true);
        if (annotation.PressedButton == "Save and Next Term" &&
            !await DimensionsAgreeAsync(source.Id, [annotation.BoxCoordinates!]))
            return Failure("The image dimensions differ from earlier annotations. Stop and ask the research administrator to check the source image.", true);

        var now = DateTime.UtcNow;
        if (!unchanged)
        {
            var lastChange = await context.AnswerRevisions.Where(revision => revision.AnswerId == answer.Id)
                .MaxAsync(revision => (DateTime?)revision.RevisedAt);
            context.AnswerRevisions.Add(new AnswerRevision
            {
                AnswerId = answer.Id, MedDataId = source.Id, UserId = user.Id, ExtractedKeyword = answer.ExtractedKeyword,
                PressedButton = answer.PressedButton, BoxCoordinates = answer.BoxCoordinates, Comment = answer.Comment,
                OutlineCopiedFrom = answer.OutlineCopiedFrom, SavedAt = lastChange ?? answer.CreatedAt, RevisedAt = now
            });
            answer.PressedButton = annotation.PressedButton;
            answer.BoxCoordinates = annotation.PressedButton == "Save and Next Term" ? annotation.BoxCoordinates : "";
            answer.PixelMask = annotation.PixelMask;
            answer.Comment = annotation.Comment ?? "";
            answer.OutlineCopiedFrom = annotation.OutlineCopiedFrom;
        }
        await AddCopiesAsync(source, user, annotation, keyword, others, now);
        await context.SaveChangesAsync();
        source.KeywordStates = await BuildKeywordStatesAsync(source.Id, user.Email);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    // The other terms an outline is also saved for: trimmed, each once, never the term itself, and only with an outline.
    private static (List<string> Others, AnnotationSaveResult? Refused) OtherTerms(AnnotatedMedData annotation, string keyword,
        IReadOnlyList<string>? alsoFor)
    {
        var others = (alsoFor ?? []).Select(term => term?.Trim() ?? "").ToList();
        if (others.Count > 0 && annotation.PressedButton != "Save and Next Term")
            return (others, Failure("Only an outline can be saved for several terms."));
        if (others.Any(term => term.Length == 0 || term == keyword) || others.Distinct().Count() != others.Count)
            return (others, Failure("Choose each other term once, and not the term being saved."));
        return (others, null);
    }

    // The first of these terms that already has an answer from this specialist on the image, if any.
    private async Task<string?> FirstAnsweredAsync(int medDataId, string email, List<string> terms) => terms.Count == 0 ? null
        : await context.AnnotatedMedDatas.AsNoTracking()
            .Where(item => item.MedDataId == medDataId && item.Email == email && terms.Contains(item.ExtractedKeyword!))
            .OrderBy(item => item.Id).Select(item => item.ExtractedKeyword).FirstOrDefaultAsync();

    // A retry of a save for several terms: every other term already holds this outline.
    private async Task<bool> CopiesInPlaceAsync(int medDataId, string email, AnnotatedMedData annotation, List<string> terms)
    {
        if (terms.Count == 0) return true;
        var saved = await context.AnnotatedMedDatas.AsNoTracking()
            .Where(item => item.MedDataId == medDataId && item.Email == email && terms.Contains(item.ExtractedKeyword!))
            .Select(item => new { item.ExtractedKeyword, item.PressedButton, item.BoxCoordinates }).ToListAsync();
        return terms.All(term => saved.Any(item => item.ExtractedKeyword == term
            && item.PressedButton == annotation.PressedButton && item.BoxCoordinates == annotation.BoxCoordinates));
    }

    // The same outline saved for other terms: each its own answer, with no timings, comment or problem report, and
    // OutlineCopiedFrom naming the term it was saved with.
    private async Task AddCopiesAsync(MedData source, User user, AnnotatedMedData annotation, string keyword,
        IEnumerable<string> terms, DateTime now)
    {
        foreach (var term in terms)
        {
            var copy = new AnnotatedMedData
            {
                MedDataId = source.Id, ExtractedKeyword = term, PressedButton = annotation.PressedButton,
                BoxCoordinates = annotation.BoxCoordinates, PixelMask = annotation.PixelMask, Comment = "", TechnicalProblem = "",
                Timestamps = "(0,0)", OutlineCopiedFrom = keyword, CreatedAt = now
            };
            CopySourceAndResearcher(source, user, copy);
            await context.AnnotatedMedDatas.AddAsync(copy);
        }
    }

    // The checks every term answer passes, new or changed. A drawn answer gets its pixel mask here, before the workflow
    // lock, so a large image never holds up other annotators.
    private static AnnotationSaveResult? CheckAnswer(User user, AnnotatedMedData annotation, out string keyword)
    {
        keyword = annotation.ExtractedKeyword?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(user.Email))
            return Failure("Your account needs an email address.");
        if (keyword.Length == 0 || (annotation.Comment?.Length ?? 0) > 4000 || (annotation.TechnicalProblem?.Length ?? 0) > 4000)
            return Failure("Choose a valid term and keep comments and problem reports below 4,000 characters.");
        if (annotation.PressedButton is not ("Save and Next Term" or "Uncertain/Skip" or "Not Visible/Abstract"))
            return Failure("Choose a valid annotation response.");
        // Only an outline can come from another term's outline, and never from its own.
        annotation.OutlineCopiedFrom = annotation.OutlineCopiedFrom?.Trim() is { Length: > 0 } from
            && annotation.PressedButton == "Save and Next Term" && from != keyword ? from : null;
        if (annotation.PressedButton == "Save and Next Term")
        {
            if (!AnnotationCoordinates.TryValidate(annotation.BoxCoordinates, out var error))
                return Failure(error);
            annotation.PixelMask = AnnotationMask.FromCoordinates(annotation.BoxCoordinates!).ToJson();
        }
        else if (!string.IsNullOrWhiteSpace(annotation.BoxCoordinates))
            return Failure("Skipped or non-visible terms must not include geometry.");
        else annotation.PixelMask = null;
        return null;
    }

    public async Task<AnnotationSaveResult> CompleteProfessionalAsync(int medDataId, User user)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
            return Failure("Your account needs an email address.");
        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(medDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return Failure("This image does not match your selected filters.", true);
        var keywords = await KeywordListAsync(medDataId);
        var answered = await context.AnnotatedMedDatas.Where(item => item.MedDataId == medDataId && item.Email == user.Email)
            .Select(item => item.ExtractedKeyword).Distinct().ToListAsync();
        if (keywords.Count == 0 || keywords.Any(keyword => !answered.Contains(keyword)))
            return Failure("Save a response for every term before moving to the next image.");
        if (source.IsAnnotated)
            return new(true);
        if (source.LockedByUserId != user.Id)
            return Failure(NoLongerAssigned, true);
        var checkedFields = await context.MetadataChecks.Where(item => item.MedDataId == medDataId && item.UserId == user.Id)
            .Select(item => item.Field).ToListAsync();
        if (MetadataCheck.Fields.Except(checkedFields).Any())
            return Failure("Confirm the image modality, speciality and body region before moving to the next image.");
        source.IsAnnotated = true;
        ClearProfessionalLock(source);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    // Skip the case: the case is out of this specialist's field. The image opens again for everyone else and starts
    // fresh, so one complete set per image still comes from one person. Anything they had saved on it leaves the results
    // tables, with a copy kept in the skip row, and they are not offered the image again.
    public async Task<AnnotationSaveResult> SkipImageAsync(int medDataId, User user)
    {
        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(medDataId);
        if (source == null) return Failure(NoLongerAssigned, true);
        // A repeated request (retry after a lost answer) finds the skip already done.
        if (await context.ImageSkips.AnyAsync(skip => skip.MedDataId == medDataId && skip.UserId == user.Id)) return new(true);
        if (source.IsAnnotated || source.LockedByUserId != user.Id) return Failure(NoLongerAssigned, true);

        var answers = await context.AnnotatedMedDatas.Where(item => item.MedDataId == medDataId && item.Email == user.Email).OrderBy(item => item.Id).ToListAsync();
        var customs = await context.CustomAnnotations.Where(item => item.MedDataId == medDataId && item.UserId == user.Id).OrderBy(item => item.Id).ToListAsync();
        var checks = await context.MetadataChecks.Where(item => item.MedDataId == medDataId && item.UserId == user.Id).OrderBy(item => item.Id).ToListAsync();
        var answerIds = answers.Select(item => item.Id).ToList();
        // Earlier versions of changed answers; they leave with their answers, so the copy keeps them too.
        var revisions = await context.AnswerRevisions.Where(item => answerIds.Contains(item.AnswerId)).OrderBy(item => item.Id).ToListAsync();
        var imageComment = await context.ImageComments.SingleOrDefaultAsync(item => item.MedDataId == medDataId && item.UserId == user.Id);
        context.ImageSkips.Add(new ImageSkip
        {
            MedDataId = medDataId, UserId = user.Id, CreatedAt = DateTime.UtcNow,
            // Annotation fields only: the skip row already says who, so exports can share this copy under any identity setting.
            DiscardedWork = answers.Count + customs.Count + checks.Count == 0 && imageComment == null ? null
                : JsonSerializer.Serialize(DiscardedWork(answers, customs, checks, revisions, imageComment))
        });
        context.AnswerRevisions.RemoveRange(revisions);
        if (imageComment != null) context.ImageComments.Remove(imageComment);
        context.AnnotatedMedDatas.RemoveRange(answers);
        context.CustomAnnotations.RemoveRange(customs);
        context.MetadataChecks.RemoveRange(checks);
        ClearProfessionalLock(source);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    public async Task<AnnotationSaveResult> SaveStudentAsync(User user, IReadOnlyList<AnnotatedByStudentsMedData> annotations)
    {
        if (annotations.Count is < 1 or > 200 || annotations.Select(item => item.MedDataId).Distinct().Count() != 1)
            return Failure("Submit between 1 and 200 annotation groups for one image.");
        if (string.IsNullOrWhiteSpace(user.Email))
            return Failure("Your account needs an email address.");
        foreach (var item in annotations)
        {
            if (string.IsNullOrWhiteSpace(item.TextualAnnotation) || item.TextualAnnotation.Length > 500)
                return Failure("Give every annotation group a label of at most 500 characters.");
            if (!AnnotationCoordinates.TryValidate(item.Coordinates, out var error))
                return Failure(error);
            item.PixelMask = AnnotationMask.FromCoordinates(item.Coordinates!).ToJson();
        }

        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(annotations[0].MedDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return Failure("This image does not match your selected filters.", true);
        var existing = await context.AnnotatedByStudentsMedDatas.Where(item => item.MedDataId == source.Id && item.Email == user.Email)
            .OrderBy(item => item.Id).ToListAsync();
        if (existing.Count > 0)
        {
            if (existing.Count == annotations.Count && existing.Zip(annotations).All(pair =>
                    pair.First.Coordinates == pair.Second.Coordinates && pair.First.TextualAnnotation == pair.Second.TextualAnnotation))
                return new(true);
            return Failure("This image already has saved annotations. Existing research data was not overwritten.", true);
        }
        if (source.IsAnnotatedByStudent || source.LockedByStudentUserId != user.Id)
            return Failure(NoLongerAssigned, true);
        if (!await DimensionsAgreeAsync(source.Id, annotations.Select(item => item.Coordinates!)))
            return Failure("All annotations must use the same original image dimensions. Reload the image and check the source.", true);
        var savedAt = DateTime.UtcNow;
        foreach (var annotation in annotations)
        {
            annotation.CreatedAt = savedAt;
            CopySourceAndResearcher(source, user, annotation);
        }
        await context.AnnotatedByStudentsMedDatas.AddRangeAsync(annotations);
        source.IsAnnotatedByStudent = true;
        ClearStudentLock(source);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    public async Task<IReadOnlyList<AnnotatedMedData>?> GetProfessionalAnnotationsAsync(int medDataId, User user)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return null;
        var image = await context.MedDatas.AsNoTracking().SingleOrDefaultAsync(item => item.Id == medDataId);
        if (image == null || image.LockedByUserId != user.Id || !UserFilters(user).Matches(image))
            return null;
        return await context.AnnotatedMedDatas.AsNoTracking()
            .Where(item => item.MedDataId == medDataId && item.Email == user.Email).OrderBy(item => item.Id).ToListAsync();
    }

    // Polled by open annotation pages, and never takes the workflow lock. It also refreshes the lock time, at most every
    // few minutes, so an image stays reserved for as long as its page is open: there is no time limit on annotating,
    // and the idle-lock sweeper only releases images whose page has been closed.
    public async Task<bool> RefreshAssignmentAsync(int medDataId, string userId, bool isStudent)
    {
        var now = DateTime.UtcNow;
        var due = now - TimeSpan.FromMinutes(5);
        var image = context.MedDatas.Where(item => item.Id == medDataId);
        if (isStudent)
        {
            var held = image.Where(item => item.LockedByStudentUserId == userId);
            return await held.Where(item => item.StudentLockedAt == null || item.StudentLockedAt < due)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.StudentLockedAt, now)) > 0 || await held.AnyAsync();
        }
        var own = image.Where(item => item.LockedByUserId == userId);
        return await own.Where(item => item.LockedAt == null || item.LockedAt < due)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.LockedAt, now)) > 0 || await own.AnyAsync();
    }

    // Custom annotations: findings the specialist names themselves. Each is saved on its own while the image is
    // assigned to them, under the same checks as term answers (valid geometry, same image dimensions, their filters).
    public async Task<(AnnotationSaveResult Result, int? Id)> SaveCustomAnnotationAsync(User user, int medDataId, string? term, string? coordinates)
    {
        term = term?.Trim();
        if (string.IsNullOrEmpty(term) || term.Length > 1000)
            return (Failure("Name what this annotation shows, in at most 1,000 characters."), null);
        if (!AnnotationCoordinates.TryValidate(coordinates, out var error))
            return (Failure(error), null);
        var mask = AnnotationMask.FromCoordinates(coordinates!).ToJson();

        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(medDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return (Failure("This image does not match your selected filters.", true), null);
        var same = await context.CustomAnnotations.Where(item => item.MedDataId == medDataId && item.UserId == user.Id
            && item.Term == term && item.Coordinates == coordinates).Select(item => (int?)item.Id).FirstOrDefaultAsync();
        // A repeated submit (double click, retry after a lost answer) returns the first save instead of a duplicate.
        if (same != null) return (new(true), same);
        if (source.IsAnnotated || source.LockedByUserId != user.Id)
            return (Failure(NoLongerAssigned, true), null);
        if (!await DimensionsAgreeAsync(source.Id, [coordinates!]))
            return (Failure("The image dimensions differ from earlier annotations. Stop and ask the research administrator to check the source image.", true), null);

        var custom = new CustomAnnotation { MedDataId = medDataId, UserId = user.Id, Term = term, Coordinates = coordinates!, PixelMask = mask, CreatedAt = DateTime.UtcNow };
        context.CustomAnnotations.Add(custom);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return (new(true), custom.Id);
    }

    public async Task<AnnotationSaveResult> DeleteCustomAnnotationAsync(User user, int customAnnotationId)
    {
        await using var transaction = await BeginWorkflowAsync();
        var custom = await context.CustomAnnotations.SingleOrDefaultAsync(item => item.Id == customAnnotationId && item.UserId == user.Id);
        if (custom == null) return new(true);
        var source = await context.MedDatas.FindAsync(custom.MedDataId);
        // Only while the image is still being annotated; completed work stays as saved.
        if (source == null || source.IsAnnotated || source.LockedByUserId != user.Id)
            return Failure(NoLongerAssigned, true);
        context.CustomAnnotations.Remove(custom);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    public async Task<IReadOnlyList<CustomAnnotation>?> GetCustomAnnotationsAsync(int medDataId, User user)
    {
        var image = await context.MedDatas.AsNoTracking().SingleOrDefaultAsync(item => item.Id == medDataId);
        if (image == null || image.LockedByUserId != user.Id || !UserFilters(user).Matches(image))
            return null;
        return await context.CustomAnnotations.AsNoTracking()
            .Where(item => item.MedDataId == medDataId && item.UserId == user.Id).OrderBy(item => item.Id).ToListAsync();
    }

    public async Task<AnnotationSaveResult> SaveMetadataChecksAsync(User user, int medDataId, IReadOnlyList<MetadataAnswer> answers)
    {
        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(medDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return Failure("This image does not match your selected filters.", true);
        var existing = await context.MetadataChecks.Where(item => item.MedDataId == medDataId && item.UserId == user.Id).ToListAsync();
        // A repeated submit (double click, retry after a lost answer) changes nothing, even after the image is completed.
        if (answers.All(answer => existing.Any(item => item.Field == answer.Field && item.Verdict == answer.Verdict
                && string.Equals(item.CorrectedValue, answer.CorrectedValue, StringComparison.OrdinalIgnoreCase))))
            return new(true);
        if (source.IsAnnotated || source.LockedByUserId != user.Id)
            return Failure(NoLongerAssigned, true);

        var now = DateTime.UtcNow;
        foreach (var answer in answers)
        {
            var shown = MetadataCheck.LabelOf(source, answer.Field);
            if (answer.Verdict == MetadataCheck.Correct && MetadataCheck.IsMissing(shown))
                return Failure("This image has no label to confirm here. Choose the right one, or select Can't tell.");
            if (answer.Verdict == MetadataCheck.Corrected && string.Equals(shown?.Trim(), answer.CorrectedValue, StringComparison.OrdinalIgnoreCase))
                return Failure("That is the label already shown. Select Yes instead.");

            var value = answer.IsNewValue ? await SpellingInUseAsync(answer.Field, answer.CorrectedValue!) : answer.CorrectedValue;
            var check = existing.SingleOrDefault(item => item.Field == answer.Field);
            if (check == null)
            {
                check = new MetadataCheck { MedDataId = medDataId, UserId = user.Id, Field = answer.Field, CreatedAt = now };
                context.MetadataChecks.Add(check);
            }
            check.ShownValue = shown;
            check.Verdict = answer.Verdict;
            check.CorrectedValue = value;
            check.IsNewValue = answer.IsNewValue;
            check.UpdatedAt = now;
        }
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    public async Task<IReadOnlyList<MetadataCheck>?> GetMetadataChecksAsync(int medDataId, User user)
    {
        var image = await context.MedDatas.AsNoTracking().SingleOrDefaultAsync(item => item.Id == medDataId);
        if (image == null || image.LockedByUserId != user.Id || !UserFilters(user).Matches(image))
            return null;
        return await context.MetadataChecks.AsNoTracking()
            .Where(item => item.MedDataId == medDataId && item.UserId == user.Id).OrderBy(item => item.Id).ToListAsync();
    }

    /// <summary>
    /// Saves the specialist's comment on the image (ImageComment, the Comments panel's Save) while the image is theirs: at any
    /// point until Next Image, including after every term is saved. Empty text removes it. Saving the same text again (a
    /// retry) changes nothing, even after the image is completed.
    /// </summary>
    public async Task<AnnotationSaveResult> SaveImageCommentAsync(User user, int medDataId, string? text)
    {
        var comment = text?.Trim() ?? "";
        if (comment.Length > ImageComment.MaxLength)
            return Failure("Keep the comment below 4,000 characters.");
        await using var transaction = await BeginWorkflowAsync();
        var source = await context.MedDatas.FindAsync(medDataId);
        if (source == null || !UserFilters(user).Matches(source))
            return Failure("This image does not match your selected filters.", true);
        var existing = await context.ImageComments.SingleOrDefaultAsync(item => item.MedDataId == medDataId && item.UserId == user.Id);
        if ((existing?.Text ?? "") == comment)
            return new(true);
        if (source.IsAnnotated || source.LockedByUserId != user.Id)
            return Failure(NoLongerAssigned, true);

        var now = DateTime.UtcNow;
        if (comment.Length == 0) context.ImageComments.Remove(existing!);
        else if (existing == null)
            context.ImageComments.Add(new ImageComment { MedDataId = medDataId, UserId = user.Id, Text = comment, CreatedAt = now, UpdatedAt = now });
        else
        {
            existing.Text = comment;
            existing.UpdatedAt = now;
        }
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(true);
    }

    public Task<ImageComment?> GetImageCommentAsync(int medDataId, string userId) =>
        context.ImageComments.AsNoTracking().SingleOrDefaultAsync(item => item.MedDataId == medDataId && item.UserId == userId);

    // Offered to everyone in the correction search, so people reuse a value instead of creating spelling variants.
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAddedMetadataValuesAsync()
    {
        var added = await context.MetadataChecks.AsNoTracking().Where(item => item.IsNewValue && item.CorrectedValue != null)
            .Select(item => new { item.Field, Value = item.CorrectedValue! }).Distinct().ToListAsync();
        return added.GroupBy(item => item.Field).ToDictionary(group => group.Key,
            group => (IReadOnlyList<string>)group.Select(item => item.Value).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase).ToList());
    }

    // The first spelling of an added value wins, so "rheumatology" and "Rheumatology" stay one value.
    private async Task<string> SpellingInUseAsync(string field, string value)
    {
        var lowered = value.ToLower();
        return await context.MetadataChecks.AsNoTracking()
            .Where(item => item.Field == field && item.IsNewValue && item.CorrectedValue != null && item.CorrectedValue.ToLower() == lowered)
            .OrderBy(item => item.Id).Select(item => item.CorrectedValue).FirstOrDefaultAsync() ?? value;
    }

    public async Task AddProblemReportAsync(ProblemReport report)
    {
        context.ProblemReports.Add(report);
        await context.SaveChangesAsync();
    }

    public async Task<bool> UpdateLock(int medDataId, string keywordStates, bool isAnnotationStarted, bool isStudent, string userId)
    {
        // Browser flags/state are not authoritative. Saved responses survive releasing a lock.
        await using var transaction = await BeginWorkflowAsync();
        var image = await context.MedDatas.FindAsync(medDataId);
        if (image == null || (isStudent ? image.LockedByStudentUserId : image.LockedByUserId) != userId)
            return false;
        if (isStudent)
            ClearStudentLock(image);
        else
        {
            var email = await context.Users.Where(user => user.Id == userId).Select(user => user.Email).SingleOrDefaultAsync();
            if (await HasProfessionalResponsesAsync(image.Id, email))
                image.KeywordStates = await BuildKeywordStatesAsync(image.Id, email);
            else
                ClearProfessionalLock(image);
        }
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task ReleaseAssignmentsAsync(string userId, bool isStudent)
    {
        await using var transaction = await BeginWorkflowAsync();
        var images = await context.MedDatas.Where(image => isStudent
                ? image.LockedByStudentUserId == userId : image.LockedByUserId == userId).ToListAsync();
        var email = await context.Users.Where(user => user.Id == userId).Select(user => user.Email).SingleOrDefaultAsync();
        foreach (var image in images)
        {
            if (isStudent) ClearStudentLock(image);
            else if (!await HasProfessionalResponsesAsync(image.Id, email)) ClearProfessionalLock(image);
        }
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    // Only the lists the person chose restrict the images; an empty list allows every value of its category.
    private static IQueryable<MedData> ApplyFilters(IQueryable<MedData> query, ImageSelectionFilters filters)
    {
        if (filters.Specialities.Length > 0)
            query = query.Where(image => image.Speciality != null && filters.Specialities.Contains(image.Speciality.Trim().ToLower()));
        if (filters.BodyRegions.Length > 0)
            query = query.Where(image => image.BodyRegion != null && filters.BodyRegions.Contains(image.BodyRegion.Trim().ToLower()));
        if (filters.Modalities.Length > 0)
            query = query.Where(image => image.Modality != null && filters.Modalities.Contains(image.Modality.Trim().ToLower()));
        return query;
    }

    /// <summary>The images one step of a participant's order covers: any of its values per category; a blank category matches any value.</summary>
    public static IQueryable<MedData> MatchingStep(IQueryable<MedData> query, ParticipantPriority step)
    {
        if (step.Modalities is { Length: > 0 } modalities)
            query = query.Where(image => image.Modality != null && modalities.Contains(image.Modality.Trim().ToLower()));
        if (step.Specialities is { Length: > 0 } specialities)
            query = query.Where(image => image.Speciality != null && specialities.Contains(image.Speciality.Trim().ToLower()));
        if (step.BodyRegions is { Length: > 0 } bodyRegions)
            query = query.Where(image => image.BodyRegion != null && bodyRegions.Contains(image.BodyRegion.Trim().ToLower()));
        return query;
    }

    internal static void ClearProfessionalLock(MedData image)
    {
        image.LockedByUserId = null;
        image.LockedAt = null;
        image.KeywordStates = null;
    }

    internal static void ClearStudentLock(MedData image)
    {
        image.LockedByStudentUserId = null;
        image.StudentLockedAt = null;
    }

    private static ImageSelectionFilters UserFilters(User user) =>
        ImageSelectionFilters.Parse(user.Speciality, user.BodyRegion, user.ImageModality);

    private Task<bool> HasProfessionalResponsesAsync(int id, string? email) =>
        context.AnnotatedMedDatas.AnyAsync(item => item.MedDataId == id && item.Email == email);

    private async Task<bool> DimensionsAgreeAsync(int id, IEnumerable<string> incoming)
    {
        var saved = await context.AnnotatedMedDatas.Where(item => item.MedDataId == id)
            .Select(item => item.BoxCoordinates).ToListAsync();
        saved.AddRange(await context.AnnotatedByStudentsMedDatas.Where(item => item.MedDataId == id)
            .Select(item => item.Coordinates).ToListAsync());
        saved.AddRange(await context.CustomAnnotations.Where(item => item.MedDataId == id)
            .Select(item => item.Coordinates).ToListAsync());
        (int Width, int Height)? expected = null;
        foreach (var json in incoming.Concat(saved.OfType<string>()))
        {
            // Legacy arrays have no reliable dimensions; retain them unchanged, without guessing.
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.GetInt32() != 1
                    || !root.TryGetProperty("coordinateSystem", out var system) || system.GetString() != "image-pixels"
                    || !root.TryGetProperty("imageWidth", out var width) || !width.TryGetInt32(out var w)
                    || !root.TryGetProperty("imageHeight", out var height) || !height.TryGetInt32(out var h)) continue;
                if (expected.HasValue && expected != (w, h)) return false;
                expected = (w, h);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or OverflowException)
            {
                // Previously saved malformed data is never rewritten as part of a new submission.
            }
        }
        return true;
    }

    private async Task<List<string>> KeywordListAsync(int id) =>
        (await context.MedDataKeywords.Where(item => item.MedDataId == id && item.Keyword != null && item.Keyword.Trim() != "")
            .OrderBy(item => item.Id).Select(item => item.Keyword!.Trim()).ToListAsync()).Distinct().ToList();

    private async Task<string> BuildKeywordStatesAsync(int id, string? email)
    {
        var keywords = await KeywordListAsync(id);
        var responses = await context.AnnotatedMedDatas.Where(item => item.MedDataId == id && item.Email == email)
            .OrderBy(item => item.Id).Select(item => new { item.ExtractedKeyword, item.PressedButton }).ToListAsync();
        var hasCurrent = false;
        return JsonSerializer.Serialize(keywords.Select(keyword =>
        {
            var response = responses.LastOrDefault(item => item.ExtractedKeyword?.Trim() == keyword);
            if (response != null) return response.PressedButton switch { "Uncertain/Skip" => 4, "Not Visible/Abstract" => 5, _ => 2 };
            if (hasCurrent) return 1;
            hasCurrent = true;
            return 3;
        }));
    }

    private Task<IDbContextTransaction> BeginWorkflowAsync() => BeginWorkflowAsync(context);

    internal static async Task<IDbContextTransaction> BeginWorkflowAsync(MedDataDbContext context, CancellationToken cancellationToken = default)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        // A short workflow lock makes claims/saves/releases atomic across PostgreSQL app instances.
        // It needs no new column and is automatically released on commit or rollback.
        if (context.Database.IsNpgsql())
            await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(58021014)", cancellationToken);
        return transaction;
    }

    // The skip row's copy of what the specialist had saved. "revisions" (earlier versions of changed answers) and
    // "imageComment" are only there when there are some, so copies made before those existed keep the same shape.
    private static Dictionary<string, object?> DiscardedWork(List<AnnotatedMedData> answers, List<CustomAnnotation> customs,
        List<MetadataCheck> checks, List<AnswerRevision> revisions, ImageComment? imageComment)
    {
        var work = new Dictionary<string, object?>
        {
            ["answers"] = answers.Select(item => new { item.ExtractedKeyword, item.PressedButton, item.BoxCoordinates, item.PixelMask, item.Comment, item.TechnicalProblem, item.Timestamps, item.OutlineCopiedFrom, item.CreatedAt }),
            ["customs"] = customs.Select(item => new { item.Term, item.Coordinates, item.PixelMask, item.CreatedAt }),
            ["checks"] = checks.Select(item => new { item.Field, item.ShownValue, item.Verdict, item.CorrectedValue, item.IsNewValue, item.UpdatedAt })
        };
        if (revisions.Count > 0)
            work["revisions"] = revisions.Select(item => new { item.ExtractedKeyword, item.PressedButton, item.BoxCoordinates, item.Comment, item.OutlineCopiedFrom, item.SavedAt, item.RevisedAt });
        if (imageComment != null)
            work["imageComment"] = new { imageComment.Text, imageComment.CreatedAt, imageComment.UpdatedAt };
        return work;
    }

    // A change that is already in place: shapes, response and comment as sent.
    private static bool SameCorrection(AnnotatedMedData existing, AnnotatedMedData incoming) =>
        existing.PressedButton == incoming.PressedButton
        && (existing.BoxCoordinates ?? "") == (incoming.PressedButton == "Save and Next Term" ? incoming.BoxCoordinates ?? "" : "")
        && (existing.Comment ?? "") == (incoming.Comment ?? "");

    private static bool SameResponse(AnnotatedMedData existing, AnnotatedMedData incoming) =>
        existing.PressedButton == incoming.PressedButton
        && (existing.BoxCoordinates ?? "") == (incoming.BoxCoordinates ?? "")
        && (existing.Comment ?? "") == (incoming.Comment ?? "")
        && (existing.TechnicalProblem ?? "") == (incoming.TechnicalProblem ?? "");

    private static AnnotationSaveResult Failure(string message, bool conflict = false) => new(false, message, conflict);

    private static void CopySourceAndResearcher(MedData source, User user, AnnotatedMedData destination)
    {
        destination.ImageUrl = source.ImageUrl;
        destination.ImageDescription = source.ImageDescription;
        destination.Sex = source.Sex;
        destination.Age = source.Age;
        destination.SkinTone = source.SkinTone;
        destination.BodyRegion = source.BodyRegion;
        destination.Diagnosis = source.Diagnosis;
        destination.TreatmentName = source.TreatmentName;
        destination.Speciality = source.Speciality;
        destination.Modality = source.Modality;
        destination.Email = user.Email;
        destination.FullName = user.FullName;
        destination.University = user.University;
        destination.Position = user.Position;
        destination.ClinicalExperience = user.ClinicalExperience;
        destination.OrcidId = user.OrcidId;
    }

    private static void CopySourceAndResearcher(MedData source, User user, AnnotatedByStudentsMedData destination)
    {
        destination.ImageUrl = source.ImageUrl;
        destination.ImageDescription = source.ImageDescription;
        destination.Sex = source.Sex;
        destination.Age = source.Age;
        destination.SkinTone = source.SkinTone;
        destination.BodyRegion = source.BodyRegion;
        destination.Diagnosis = source.Diagnosis;
        destination.TreatmentName = source.TreatmentName;
        destination.Speciality = source.Speciality;
        destination.Modality = source.Modality;
        destination.Email = user.Email;
        destination.FullName = user.FullName;
        destination.University = user.University;
        destination.Position = user.Position;
        destination.ClinicalExperience = user.ClinicalExperience;
        destination.OrcidId = user.OrcidId;
    }
}
