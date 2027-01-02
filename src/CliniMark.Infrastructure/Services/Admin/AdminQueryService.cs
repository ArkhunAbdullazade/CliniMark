using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CliniMark.Infrastructure.Services.Admin;

/// <summary>
/// Read-only queries for the admin panel. Nothing here takes the workflow lock or tracks entities, and PostgreSQL
/// readers never block the annotators' writes. Each command is capped so a slow page cannot pile up.
/// </summary>
public sealed class AdminQueryService
{
    public const int PageSize = 50;
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(30);
    private readonly MedDataDbContext context;
    private readonly IMemoryCache cache;
    private readonly AdminOptions options;

    public AdminQueryService(MedDataDbContext context, IMemoryCache cache, IOptions<AdminOptions> options)
    {
        this.context = context;
        this.cache = cache;
        this.options = options.Value;
        context.Database.SetCommandTimeout(15);
    }

    public TimeSpan StaleAfter => options.StaleAfter;

    public async Task<OverviewStats> GetOverviewAsync(bool fresh = false, CancellationToken cancellationToken = default)
    {
        // Dashboards are cached briefly so repeated refreshes cost the database almost nothing.
        if (cache.TryGetValue("admin-overview", out OverviewStats? cached) && cached != null
            && (!fresh || DateTime.UtcNow - cached.GeneratedAt < TimeSpan.FromSeconds(5)))
            return cached;
        var stats = await BuildOverviewAsync(cancellationToken);
        cache.Set("admin-overview", stats, TimeSpan.FromSeconds(60));
        return stats;
    }

    private async Task<OverviewStats> BuildOverviewAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var images = await ImageFactsAsync(cancellationToken);
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var specialistTimes = await context.AnnotatedMedDatas.AsNoTracking().Where(item => item.CreatedAt != null)
            .Select(item => new { item.CreatedAt, item.Email }).ToListAsync(cancellationToken);
        var studentTimes = await context.AnnotatedByStudentsMedDatas.AsNoTracking().Where(item => item.CreatedAt != null)
            .Select(item => new { item.CreatedAt, item.Email }).ToListAsync(cancellationToken);
        var mix = await context.AnnotatedMedDatas.AsNoTracking().GroupBy(item => item.PressedButton)
            .Select(group => new { group.Key, Count = group.Count() }).ToListAsync(cancellationToken);
        var timings = (await context.AnnotatedMedDatas.AsNoTracking().Where(item => item.PressedButton == AdminData.SaveButton)
            .Select(item => item.Timestamps).ToListAsync(cancellationToken)).Select(ResponseTimings.Parse)
            .Where(item => item.FirstDrawMs != null).ToList();
        var specialistCount = await context.AnnotatedMedDatas.CountAsync(cancellationToken);
        var studentCount = await context.AnnotatedByStudentsMedDatas.CountAsync(cancellationToken);
        var locks = await GetLocksAsync(cancellationToken);

        // Active in the last 15 minutes, per role: the Overview counts specialists, the Students page students.
        var activeSince = now - TimeSpan.FromMinutes(15);
        var active = specialistTimes.Where(item => item.CreatedAt >= activeSince)
            .Select(item => people.ByEmail(item.Email)?.Id).OfType<string>().ToHashSet();
        active.UnionWith(images.Where(image => image.LockedAt >= activeSince && image.SpecialistHolder != null).Select(image => image.SpecialistHolder!));
        var activeStudents = studentTimes.Where(item => item.CreatedAt >= activeSince)
            .Select(item => people.ByEmail(item.Email)?.Id).OfType<string>().ToHashSet();
        activeStudents.UnionWith(images.Where(image => image.StudentLockedAt >= activeSince && image.StudentHolder != null).Select(image => image.StudentHolder!));

        var categories = new Dictionary<string, IReadOnlyList<CategoryProgress>>
        {
            ["Speciality"] = Categories(images, image => image.Speciality),
            ["Modality"] = Categories(images, image => image.Modality),
            ["Body region"] = Categories(images, image => image.BodyRegion)
        };

        var specialists = people.All.Where(person => person.Role == "Professional").ToList();
        var students = people.All.Where(person => person.IsStudent).ToList();
        // Registrations still waiting (or not accepted) are offered no images, so they reach nothing and have nothing left.
        var nothingLeft = people.All.Where(person => person.Role is "Professional" or "Medical_Student" && person.HasAccess)
            .Where(person => OpenImagesFor(person, images) == 0)
            .Select(person => new PersonRef(person.Id, person.DisplayName, person.Role)).ToList();
        var studentsNothingLeft = nothingLeft.Where(person => person.Role == "Medical_Student").ToList();
        nothingLeft = nothingLeft.Where(person => person.Role == "Professional").ToList();

        return new OverviewStats(
            now,
            images.Count,
            Progress(images, student: false),
            Progress(images, student: true),
            images.Count(image => image.IsAnnotated && image.IsAnnotatedByStudent),
            specialists.Count,
            students.Count,
            active.Count,
            locks.Count(item => item.State == LockState.Stale),
            locks.Count(item => item.HasPartialWork),
            specialistCount,
            studentCount,
            categories,
            Hourly(specialistTimes.Select(item => item.CreatedAt!.Value), studentTimes.Select(item => item.CreatedAt!.Value)),
            Hourly(specialists.Where(person => person.CreatedAt != null).Select(person => person.CreatedAt!.Value),
                students.Where(person => person.CreatedAt != null).Select(person => person.CreatedAt!.Value)),
            mix.OrderByDescending(item => item.Count).Select(item => new HistogramBin(item.Key ?? "(none)", item.Count)).ToList(),
            Histogram(timings.Select(item => item.FirstDrawMs!.Value / 1000.0)),
            Histogram(timings.Select(item => item.DrawingMs!.Value / 1000.0)),
            images.Count(image => image.EligibleFor(false) && !image.IsAnnotated && !specialists.Any(person => person.HasAccess && image.Matches(person))),
            images.Count(image => image.EligibleFor(true) && !image.IsAnnotatedByStudent && !students.Any(person => person.HasAccess && image.Matches(person))),
            nothingLeft,
            images.Count(image => !image.HasUrl),
            images.Count(image => !image.HasKeyword),
            activeStudents.Count,
            studentsNothingLeft);
    }

    /// <summary>Registrations waiting for the study team's decision: always counted afresh, for the menu badge.</summary>
    public Task<int> CountWaitingAsync(CancellationToken cancellationToken = default) =>
        context.Users.CountAsync(user => user.AccessStatus == ParticipantAccess.Pending, cancellationToken);

    /// <summary>Called after a change from the panel, so the next overview shows it at once.</summary>
    public void InvalidateOverview() => cache.Remove("admin-overview");

    public async Task<IReadOnlyList<Person>> GetPeopleAsync(CancellationToken cancellationToken = default) =>
        (await AdminData.LoadPeopleAsync(context, cancellationToken)).All;

    public async Task<CategoryOptions> GetCategoryOptionsAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue("admin-categories", out CategoryOptions? cached) && cached != null) return cached;
        // Values of images in the study only, so a category whose images all left the study (such as the two retired on
        // 2026-12-30) is no longer offered.
        var rows = await context.MedDatas.AsNoTracking().Where(image => image.ExcludedAt == null)
            .Select(image => new { image.Speciality, image.Modality, image.BodyRegion }).Distinct().ToListAsync(cancellationToken);
        static IReadOnlyList<string> Values(IEnumerable<string?> values) =>
            values.Select(AdminData.Normalize).Where(value => value.Length > 0).Distinct().Order().ToList();
        var options = new CategoryOptions(Values(rows.Select(row => row.Speciality)), Values(rows.Select(row => row.Modality)),
            Values(rows.Select(row => row.BodyRegion)));
        cache.Set("admin-categories", options, TimeSpan.FromMinutes(10));
        return options;
    }

    public async Task<Paged<ImageRow>> GetImagesAsync(ImageQuery query, CancellationToken cancellationToken = default)
    {
        var images = FilterImages(query);
        var total = await images.CountAsync(cancellationToken);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PageSize)));
        var rows = await images.OrderBy(image => image.Id).Skip((page - 1) * PageSize).Take(PageSize).Select(image => new
        {
            image.Id, image.Pmcid, image.ImageUrl, image.Speciality, image.Modality, image.BodyRegion, image.Diagnosis,
            image.IsAnnotated, image.IsAnnotatedByStudent, image.LockedByUserId, image.LockedByStudentUserId, image.ExcludedAt,
            Keywords = image.MedDataKeywords!.Count(keyword => keyword.Keyword != null && keyword.Keyword.Trim() != ""),
            SpecialistResponses = context.AnnotatedMedDatas.Count(answer => answer.MedDataId == image.Id),
            StudentGroups = context.AnnotatedByStudentsMedDatas.Count(group => group.MedDataId == image.Id)
        }).ToListAsync(cancellationToken);
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        return new Paged<ImageRow>(rows.Select(row => new ImageRow(row.Id, row.Pmcid, row.ImageUrl, row.Speciality, row.Modality,
            row.BodyRegion, row.Diagnosis, row.IsAnnotated, row.IsAnnotatedByStudent, people.Ref(row.LockedByUserId),
            people.Ref(row.LockedByStudentUserId), row.Keywords, row.SpecialistResponses, row.StudentGroups, row.ExcludedAt != null)).ToList(), page, PageSize, total);
    }

    /// <summary>Where an image sits in the Images page's list for these filters (ordered by id, as the page is).</summary>
    public async Task<ImageListSteps> GetImageListStepsAsync(ImageQuery query, int imageId, CancellationToken cancellationToken = default) =>
        ImageListSteps.For(await FilterImages(query).OrderBy(image => image.Id).Select(image => image.Id).ToListAsync(cancellationToken), imageId, PageSize);

    /// <summary>How many images match the Images page's filters, and where the specialists stand with them.</summary>
    public async Task<ImageSummary> GetImageSummaryAsync(ImageQuery query, CancellationToken cancellationToken = default)
    {
        var counts = await FilterImages(query).GroupBy(image => 1).Select(group => new
        {
            Total = group.Count(),
            Done = group.Count(image => image.IsAnnotated),
            InProgress = group.Count(image => !image.IsAnnotated && image.LockedByUserId != null),
            Removed = group.Count(image => image.ExcludedAt != null)
        }).SingleOrDefaultAsync(cancellationToken);
        return counts == null ? new ImageSummary(0, 0, 0, 0) : new ImageSummary(counts.Total, counts.Done, counts.InProgress, counts.Removed);
    }

    // Within each list any chosen value matches; the lists, the search and the two status lists must all match.
    private IQueryable<MedData> FilterImages(ImageQuery query)
    {
        var images = context.MedDatas.AsNoTracking();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (int.TryParse(search, out var id)) images = images.Where(image => image.Id == id);
            else
            {
                var text = search.ToLower();
                images = images.Where(image => (image.Pmcid != null && image.Pmcid.ToLower().Contains(text))
                    || (image.Diagnosis != null && image.Diagnosis.ToLower().Contains(text))
                    || (image.ImageDescription != null && image.ImageDescription.ToLower().Contains(text))
                    || image.MedDataKeywords!.Any(keyword => keyword.Keyword != null && keyword.Keyword.ToLower().Contains(text)));
            }
        }
        images = FilterCategories(images, AdminData.Clean(query.Speciality), AdminData.Clean(query.Modality), AdminData.Clean(query.BodyRegion));

        var specialist = AdminData.Clean(query.SpecialistStatus);
        if (specialist.Length > 0)
        {
            bool open = specialist.Contains("open"), inProgress = specialist.Contains("in-progress"), removed = specialist.Contains("removed"),
                partial = specialist.Contains("partial"), done = specialist.Contains("done");
            images = images.Where(image =>
                (open && image.ExcludedAt == null && !image.IsAnnotated && image.LockedByUserId == null)
                || (inProgress && !image.IsAnnotated && image.LockedByUserId != null)
                || (removed && image.ExcludedAt != null)
                || (partial && !image.IsAnnotated && context.AnnotatedMedDatas.Any(answer => answer.MedDataId == image.Id))
                || (done && image.IsAnnotated));
        }
        var term = AdminData.Normalize(query.Term);
        if (term.Length > 0)
            images = images.Where(image => image.MedDataKeywords!.Any(keyword => keyword.Keyword != null && keyword.Keyword.Trim().ToLower() == term));
        var buttons = Answers.Buttons(query.Answer);
        if (buttons.Length > 0)
            images = term.Length > 0
                ? images.Where(image => context.AnnotatedMedDatas.Any(answer => answer.MedDataId == image.Id && answer.ExtractedKeyword != null
                    && answer.ExtractedKeyword.Trim().ToLower() == term && buttons.Contains(answer.PressedButton)))
                : images.Where(image => context.AnnotatedMedDatas.Any(answer => answer.MedDataId == image.Id && buttons.Contains(answer.PressedButton)));

        var student = AdminData.Clean(query.StudentStatus);
        if (student.Length > 0)
        {
            bool open = student.Contains("open"), inProgress = student.Contains("in-progress"), done = student.Contains("done");
            images = images.Where(image =>
                (open && image.ExcludedAt == null && !image.IsAnnotatedByStudent && image.LockedByStudentUserId == null)
                || (inProgress && !image.IsAnnotatedByStudent && image.LockedByStudentUserId != null)
                || (done && image.IsAnnotatedByStudent));
        }
        return images;
    }

    public async Task<ImageDetail?> GetImageAsync(int id, CancellationToken cancellationToken = default)
    {
        var image = await context.MedDatas.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (image == null) return null;
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var keywords = (await context.MedDataKeywords.AsNoTracking()
                .Where(keyword => keyword.MedDataId == id && keyword.Keyword != null && keyword.Keyword.Trim() != "")
                .OrderBy(keyword => keyword.Id).Select(keyword => keyword.Keyword!).ToListAsync(cancellationToken))
            .Select(keyword => keyword.Trim()).Distinct().ToList();
        var answers = await context.AnnotatedMedDatas.AsNoTracking().Where(answer => answer.MedDataId == id)
            .OrderBy(answer => answer.Id).ToListAsync(cancellationToken);
        var groups = await context.AnnotatedByStudentsMedDatas.AsNoTracking().Where(group => group.MedDataId == id)
            .OrderBy(group => group.Id).ToListAsync(cancellationToken);
        var customs = await context.CustomAnnotations.AsNoTracking().Where(custom => custom.MedDataId == id)
            .OrderBy(custom => custom.Id).ToListAsync(cancellationToken);
        var checks = await context.MetadataChecks.AsNoTracking().Where(check => check.MedDataId == id)
            .OrderBy(check => check.Id).ToListAsync(cancellationToken);
        var imageComments = await context.ImageComments.AsNoTracking().Where(comment => comment.MedDataId == id)
            .OrderBy(comment => comment.Id).ToListAsync(cancellationToken);
        var earlier = (await context.AnswerRevisions.AsNoTracking().Where(revision => revision.MedDataId == id)
                .OrderBy(revision => revision.Id).ToListAsync(cancellationToken))
            .GroupBy(revision => revision.AnswerId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<EarlierAnswer>)group.Select(revision => new EarlierAnswer(revision.PressedButton,
                !string.IsNullOrWhiteSpace(revision.BoxCoordinates), revision.Comment, revision.SavedAt, revision.RevisedAt)).ToList());

        var sets = answers.GroupBy(answer => answer.Email ?? "", StringComparer.OrdinalIgnoreCase).Select(set =>
        {
            var answered = set.Select(answer => answer.ExtractedKeyword?.Trim()).Where(term => term != null && keywords.Contains(term)).Distinct().Count();
            var person = people.ByEmail(set.Key);
            return new AnnotatorSet(person?.Id, person?.DisplayName ?? "Removed account", answered, keywords.Count,
                keywords.Count > 0 && answered == keywords.Count, set.Max(answer => answer.CreatedAt));
        }).ToList();
        var complete = sets.Where(set => set.Complete).Select(set => set.UserId).ToHashSet();

        return new ImageDetail(image, keywords,
            answers.Select(answer =>
            {
                var person = people.ByEmail(answer.Email);
                var (first, drawing) = ResponseTimings.Parse(answer.Timestamps);
                return new SpecialistAnswer(answer.Id, answer.ExtractedKeyword, answer.PressedButton, answer.BoxCoordinates, answer.Comment, answer.TechnicalProblem,
                    first, drawing, answer.CreatedAt, person?.Id, person?.DisplayName ?? "Removed account", complete.Contains(person?.Id),
                    earlier.GetValueOrDefault(answer.Id) ?? [], answer.OutlineCopiedFrom);
            }).ToList(),
            sets,
            groups.Select(group =>
            {
                var person = people.ByEmail(group.Email);
                return new StudentGroup(group.Id, group.TextualAnnotation, group.Coordinates, group.CreatedAt, person?.Id,
                    person?.DisplayName ?? "Removed account");
            }).ToList(),
            Holder(people, image.LockedByUserId, image.LockedAt),
            Holder(people, image.LockedByStudentUserId, image.StudentLockedAt),
            customs.Select(custom =>
            {
                var person = people.ById(custom.UserId);
                return new CustomRow(custom.Id, custom.Term, custom.Coordinates, custom.CreatedAt, person?.Id, person?.DisplayName ?? "Removed account");
            }).ToList(),
            checks.Select(check =>
            {
                var person = people.ById(check.UserId);
                return new MetadataCheckRow(check.Field, check.ShownValue, check.Verdict, check.CorrectedValue, check.IsNewValue, check.UpdatedAt,
                    person?.Id, person?.DisplayName ?? "Removed account");
            }).ToList(),
            imageComments.Select(comment =>
            {
                var person = people.ById(comment.UserId);
                return new ImageCommentRow(comment.Text, comment.UpdatedAt, person?.Id, person?.DisplayName ?? "Removed account");
            }).ToList());
    }

    public async Task<IReadOnlyList<LockRow>> GetLocksAsync(CancellationToken cancellationToken = default)
    {
        var locked = await context.MedDatas.AsNoTracking()
            .Where(image => image.LockedByUserId != null || image.LockedByStudentUserId != null)
            .Select(image => new
            {
                image.Id, image.Speciality, image.Modality, image.BodyRegion, image.LockedByUserId, image.LockedAt,
                image.LockedByStudentUserId, image.StudentLockedAt,
                Terms = image.MedDataKeywords!.Where(keyword => keyword.Keyword != null && keyword.Keyword.Trim() != "")
                    .Select(keyword => keyword.Keyword!.Trim()).Distinct().Count()
            }).ToListAsync(cancellationToken);
        if (locked.Count == 0) return [];
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var ids = locked.Where(image => image.LockedByUserId != null).Select(image => image.Id).ToList();
        var saves = await context.AnnotatedMedDatas.AsNoTracking().Where(answer => ids.Contains(answer.MedDataId))
            .Select(answer => new { answer.MedDataId, answer.Email, answer.ExtractedKeyword, answer.CreatedAt }).ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var rows = new List<LockRow>();
        foreach (var image in locked)
        {
            if (image.LockedByUserId != null)
            {
                var holder = people.ById(image.LockedByUserId);
                var own = saves.Where(save => save.MedDataId == image.Id && holder?.Email != null
                    && string.Equals(save.Email, holder.Email, StringComparison.OrdinalIgnoreCase)).ToList();
                var lastSave = own.Max(save => save.CreatedAt);
                rows.Add(new LockRow(false, image.Id, image.Speciality, image.Modality, image.BodyRegion, image.LockedByUserId,
                    holder?.DisplayName ?? "Removed account", holder?.Email, image.LockedAt, lastSave,
                    own.Select(save => save.ExtractedKeyword?.Trim()).Distinct().Count(), image.Terms,
                    StateOf(Latest(image.LockedAt, lastSave), now)));
            }
            if (image.LockedByStudentUserId != null)
            {
                var holder = people.ById(image.LockedByStudentUserId);
                rows.Add(new LockRow(true, image.Id, image.Speciality, image.Modality, image.BodyRegion, image.LockedByStudentUserId,
                    holder?.DisplayName ?? "Removed account", holder?.Email, image.StudentLockedAt, null, 0, 0,
                    StateOf(image.StudentLockedAt, now)));
            }
        }
        return rows.OrderByDescending(row => row.State).ThenBy(row => row.LastActivity ?? DateTime.MinValue).ToList();
    }

    public async Task<IReadOnlyList<ParticipantRow>> GetParticipantsAsync(CancellationToken cancellationToken = default)
    {
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var images = await ImageFactsAsync(cancellationToken);
        var complete = await AdminData.LoadCompleteSetsAsync(context, cancellationToken);
        var specialist = await context.AnnotatedMedDatas.AsNoTracking().GroupBy(answer => answer.Email)
            .Select(group => new { Email = group.Key, Responses = group.Count(), Images = group.Select(answer => answer.MedDataId).Distinct().Count(), Last = group.Max(answer => answer.CreatedAt) })
            .ToListAsync(cancellationToken);
        var student = await context.AnnotatedByStudentsMedDatas.AsNoTracking().GroupBy(group => group.Email)
            .Select(group => new { Email = group.Key, Responses = group.Count(), Images = group.Select(item => item.MedDataId).Distinct().Count(), Last = group.Max(item => item.CreatedAt) })
            .ToListAsync(cancellationToken);
        var completeByEmail = complete.GroupBy(set => set.Email).ToDictionary(group => group.Key, group => group.Count());
        var times = (await ParticipantTimes.LoadAsync(context, people, null, cancellationToken)).GroupBy(entry => entry.UserId)
            .ToDictionary(group => group.Key, group => (Time: TimeSpent.Sum(group.Select(entry => entry.Time)), Last: group.Max(entry => entry.LastAt)));

        return people.All.Where(person => person.Role is "Professional" or "Medical_Student").Select(person =>
        {
            var email = person.Email ?? "";
            var work = person.IsStudent
                ? student.FirstOrDefault(item => string.Equals(item.Email, email, StringComparison.OrdinalIgnoreCase))
                : specialist.FirstOrDefault(item => string.Equals(item.Email, email, StringComparison.OrdinalIgnoreCase));
            var locks = images.Where(image => (person.IsStudent ? image.StudentHolder : image.SpecialistHolder) == person.Id).ToList();
            var completed = person.IsStudent ? work?.Images ?? 0 : completeByEmail.GetValueOrDefault(email.ToLowerInvariant());
            var lastLock = locks.Max(image => person.IsStudent ? image.StudentLockedAt : image.LockedAt);
            // Time on an image page counts as activity too, including images they skipped or opened without saving.
            var timed = times.TryGetValue(person.Id, out var time) ? time : (Time: TimeSpent.None, Last: (DateTime?)null);
            return new ParticipantRow(person, completed, person.IsStudent ? 0 : (work?.Images ?? 0) - completed, work?.Responses ?? 0,
                locks.Select(image => image.Id).ToList(), Latest(Latest(work?.Last, lastLock), timed.Last), OpenImagesFor(person, images),
                timed.Time);
        }).OrderByDescending(row => row.LastActiveAt ?? DateTime.MinValue).ThenBy(row => row.Person.DisplayName).ToList();
    }

    public async Task<ParticipantDetail?> GetParticipantAsync(string id, CancellationToken cancellationToken = default)
    {
        var row = (await GetParticipantsAsync(cancellationToken)).FirstOrDefault(item => item.Person.Id == id);
        if (row == null) return null;
        var email = row.Person.Email ?? "";
        List<ParticipantWork> work;
        var answersByKind = ParticipantAnswers.None;
        if (row.Person.IsStudent)
        {
            work = (await context.AnnotatedByStudentsMedDatas.AsNoTracking().Where(group => group.Email == email)
                    .GroupBy(group => new { group.MedDataId, group.Speciality, group.Modality })
                    .Select(group => new { group.Key.MedDataId, group.Key.Speciality, group.Key.Modality, Groups = group.Count(), Last = group.Max(item => item.CreatedAt) })
                    .ToListAsync(cancellationToken))
                .Select(item => new ParticipantWork(item.MedDataId, item.Speciality, item.Modality, item.Groups, item.Groups, true,
                    row.LockedImages.Contains(item.MedDataId), item.Last)).ToList();
        }
        else
        {
            var answers = await context.AnnotatedMedDatas.AsNoTracking().Where(answer => answer.Email == email)
                .Select(answer => new { answer.MedDataId, answer.Speciality, answer.Modality, answer.ExtractedKeyword, answer.CreatedAt, answer.PressedButton })
                .ToListAsync(cancellationToken);
            var ids = answers.Select(answer => answer.MedDataId).Distinct().ToList();
            var terms = (await context.MedDataKeywords.AsNoTracking()
                    .Where(keyword => ids.Contains(keyword.MedDataId) && keyword.Keyword != null && keyword.Keyword.Trim() != "")
                    .Select(keyword => new { keyword.MedDataId, keyword.Keyword }).ToListAsync(cancellationToken))
                .GroupBy(keyword => keyword.MedDataId).ToDictionary(group => group.Key, group => group.Select(item => item.Keyword!.Trim()).ToHashSet());
            work = answers.GroupBy(answer => answer.MedDataId).Select(group =>
            {
                var total = terms.GetValueOrDefault(group.Key)?.Count ?? 0;
                var answered = group.Select(answer => answer.ExtractedKeyword?.Trim()).Distinct()
                    .Count(term => term != null && terms.GetValueOrDefault(group.Key)?.Contains(term) == true);
                return new ParticipantWork(group.Key, group.First().Speciality, group.First().Modality, answered, total,
                    total > 0 && answered == total, row.LockedImages.Contains(group.Key), group.Max(answer => answer.CreatedAt),
                    Outlined: group.Count(answer => answer.PressedButton == Answers.SaveButton),
                    NotVisible: group.Count(answer => answer.PressedButton == Answers.NotVisibleButton),
                    Uncertain: group.Count(answer => answer.PressedButton == Answers.UncertainButton));
            }).ToList();
            // Cases they skipped ("Skip the case"): their answers there left the results when they skipped, so these join the
            // list on their own, dated when they skipped.
            var skips = (await context.ImageSkips.AsNoTracking().Where(skip => skip.UserId == id)
                    .Select(skip => new { skip.MedDataId, skip.CreatedAt }).ToListAsync(cancellationToken))
                .GroupBy(skip => skip.MedDataId).ToDictionary(group => group.Key, group => group.Max(skip => skip.CreatedAt));
            work = work.Select(item => skips.ContainsKey(item.ImageId) ? item with { Skipped = true } : item).ToList();
            work.AddRange(skips.Where(skip => work.All(item => item.ImageId != skip.Key))
                .Select(skip => new ParticipantWork(skip.Key, null, null, 0, 0, false, false, skip.Value, Skipped: true)));
            answersByKind = new ParticipantAnswers(answers.Count(answer => answer.PressedButton == Answers.SaveButton),
                answers.Count(answer => answer.PressedButton == Answers.NotVisibleButton),
                answers.Count(answer => answer.PressedButton == Answers.UncertainButton), skips.Count);
        }
        foreach (var locked in row.LockedImages.Where(id => work.All(item => item.ImageId != id)))
            work.Add(new ParticipantWork(locked, null, null, 0, 0, false, true, null));
        // Every row carries the image's own categories, for the list's filters.
        var workIds = work.Select(item => item.ImageId).ToList();
        var labels = await context.MedDatas.AsNoTracking().Where(image => workIds.Contains(image.Id))
            .Select(image => new { image.Id, image.Speciality, image.Modality, image.BodyRegion }).ToDictionaryAsync(image => image.Id, cancellationToken);
        work = work.Select(item => labels.TryGetValue(item.ImageId, out var label)
            ? item with { Speciality = label.Speciality ?? item.Speciality, Modality = label.Modality ?? item.Modality, BodyRegion = label.BodyRegion }
            : item).ToList();
        return new ParticipantDetail(row, OrderWork(work), answersByKind);
    }

    /// <summary>
    /// The previous and next image in a participant's Images worked on list, with that list's filters, for stepping
    /// through their work from the image page. Built from <see cref="GetParticipantAsync"/>, so both always agree.
    /// </summary>
    public async Task<ParticipantImageSteps?> GetParticipantImageStepsAsync(string participantId, int imageId, WorkQuery? filters = null,
        CancellationToken cancellationToken = default)
    {
        var detail = await GetParticipantAsync(participantId, cancellationToken);
        if (detail == null) return null;
        filters ??= new WorkQuery();
        var order = filters.Apply(detail.Work).Select(item => item.ImageId).ToList();
        var steps = ImageListSteps.For(order, imageId, PageSize);
        return new ParticipantImageSteps(detail.Row.Person, steps.Position, steps.Count, steps.PreviousId, steps.NextId, filters.ActiveFilters > 0);
    }

    // A participant's Images worked on list: current locks first, then the most recent saves. The image id settles ties,
    // so the participant page and the image page's Previous and Next always agree.
    private static List<ParticipantWork> OrderWork(IEnumerable<ParticipantWork> work) => work
        .OrderByDescending(item => item.Locked).ThenByDescending(item => item.LastSaveAt ?? DateTime.MinValue).ThenByDescending(item => item.ImageId)
        .ToList();

    /// <summary>The time a participant spent on each image they opened or saved work for, most recent first.</summary>
    public async Task<ParticipantTime?> GetParticipantTimeAsync(string id, CancellationToken cancellationToken = default)
    {
        var detail = await GetParticipantAsync(id, cancellationToken);
        if (detail == null) return null;
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var entries = (await ParticipantTimes.LoadAsync(context, people, detail.Row.Person, cancellationToken)).ToDictionary(entry => entry.ImageId);
        var work = detail.Work.ToDictionary(item => item.ImageId);
        var skipped = (await context.ImageSkips.AsNoTracking().Where(skip => skip.UserId == id).Select(skip => skip.MedDataId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var ids = entries.Keys.Union(work.Keys).ToList();
        var labels = await context.MedDatas.AsNoTracking().Where(image => ids.Contains(image.Id))
            .Select(image => new { image.Id, image.Speciality, image.Modality }).ToDictionaryAsync(image => image.Id, cancellationToken);
        var rows = ids.Select(imageId =>
        {
            var entry = entries.GetValueOrDefault(imageId);
            var item = work.GetValueOrDefault(imageId);
            var label = labels.GetValueOrDefault(imageId);
            var state = item?.Locked == true ? ImageTimeState.InProgress
                : item?.Complete == true ? ImageTimeState.Complete
                : skipped.Contains(imageId) ? ImageTimeState.Skipped
                : item?.Answered > 0 ? ImageTimeState.Incomplete
                : ImageTimeState.Opened;
            return new ImageTimeRow(imageId, label?.Speciality ?? item?.Speciality, label?.Modality ?? item?.Modality, state,
                entry?.Time ?? TimeSpent.None, entry?.Openings ?? 0, entry?.FirstAt, Latest(entry?.LastAt, item?.LastSaveAt));
        }).OrderByDescending(row => row.LastAt ?? DateTime.MinValue).ThenByDescending(row => row.ImageId).ToList();
        return new ParticipantTime(detail.Row, rows);
    }

    /// <summary>
    /// The whole study's term totals as the Medical terms page counts them with no filter, cached for a minute like the
    /// Overview. The specialists' Progress window shows them.
    /// </summary>
    public async Task<TermSummary> GetTermTotalsAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue("study-term-totals", out TermSummary? cached) && cached != null) return cached;
        var (_, summary) = await GetTermsAsync(new TermQuery(), cancellationToken);
        cache.Set("study-term-totals", summary, TimeSpan.FromSeconds(60));
        return summary;
    }

    /// <summary>
    /// The Medical terms page. Terms come from the images in the study (with a link) that match the category filters;
    /// a term counts as annotated on an image once any specialist answered it there, in a complete set or not.
    /// </summary>
    public async Task<(Paged<TermRow> Rows, TermSummary Summary)> GetTermsAsync(TermQuery query, CancellationToken cancellationToken = default)
    {
        var images = FilterCategories(context.MedDatas.AsNoTracking().Where(image => image.ExcludedAt == null && image.ImageUrl != null && image.ImageUrl.Trim() != ""),
            AdminData.Clean(query.Speciality), AdminData.Clean(query.Modality), AdminData.Clean(query.BodyRegion));
        var listed = await (from keyword in context.MedDataKeywords.AsNoTracking()
                            join image in images on keyword.MedDataId equals image.Id
                            where keyword.Keyword != null && keyword.Keyword.Trim() != ""
                            select new { keyword.MedDataId, keyword.Keyword }).ToListAsync(cancellationToken);
        var answered = (await (from answer in context.AnnotatedMedDatas.AsNoTracking()
                               join image in images on answer.MedDataId equals image.Id
                               where answer.ExtractedKeyword != null
                               select new { answer.MedDataId, answer.ExtractedKeyword, answer.PressedButton }).ToListAsync(cancellationToken))
            .GroupBy(answer => (answer.MedDataId, Term: AdminData.Normalize(answer.ExtractedKeyword)))
            .ToDictionary(group => group.Key, group => group.Select(answer => answer.PressedButton).ToHashSet());

        var rows = listed.GroupBy(item => AdminData.Normalize(item.Keyword)).Select(group =>
        {
            // Shown as most often written; each image counts once, however often it lists the term.
            var shown = group.GroupBy(item => item.Keyword!.Trim()).OrderByDescending(spelling => spelling.Count()).ThenBy(spelling => spelling.Key, StringComparer.Ordinal).First().Key;
            int images = 0, done = 0, outlined = 0, notVisible = 0, uncertain = 0;
            foreach (var imageId in group.Select(item => item.MedDataId).Distinct())
            {
                images++;
                if (!answered.TryGetValue((imageId, group.Key), out var buttons)) continue;
                done++;
                if (buttons.Contains(AdminData.SaveButton)) outlined++;
                else if (buttons.Contains(Answers.NotVisibleButton)) notVisible++;
                else uncertain++;
            }
            return new TermRow(shown, images, done, outlined, notVisible, uncertain);
        }).ToList();

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search)) rows = rows.Where(row => row.Term.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        var summary = new TermSummary(rows.Count, rows.Count(row => row.AnsweredImages > 0), rows.Count(row => row.AnsweredImages == row.Images),
            rows.Sum(row => row.Images), rows.Sum(row => row.AnsweredImages), rows.Count(row => row.Outlined > 0), rows.Count(row => row.NotVisible > 0),
            rows.Count(row => row.Uncertain > 0));
        var statuses = AdminData.Clean(query.Status);
        if (statuses.Length > 0) rows = rows.Where(row => statuses.Contains(row.Status)).ToList();
        var kinds = AdminData.Clean(query.Answer);
        if (kinds.Length > 0) rows = rows.Where(row => kinds.Any(row.AnsweredAs)).ToList();
        IEnumerable<TermRow> ordered = query.Sort switch
        {
            "images" => rows.OrderByDescending(row => row.Images).ThenBy(row => row.Term, StringComparer.OrdinalIgnoreCase),
            "left" => rows.OrderByDescending(row => row.Left).ThenByDescending(row => row.Images).ThenBy(row => row.Term, StringComparer.OrdinalIgnoreCase),
            _ => rows.OrderBy(row => row.Term, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Term, StringComparer.Ordinal)
        };
        var page = ClampPage(query.Page, rows.Count);
        return (new Paged<TermRow>(ordered.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, PageSize, rows.Count), summary);
    }

    /// <summary>
    /// The Analysis page: every combination of modality, speciality and body region among the images specialists can
    /// annotate, ranked so the ones furthest from the goal come first, and the balance of each single category.
    /// </summary>
    public async Task<AnalysisResult> GetAnalysisAsync(AnalysisQuery query, CancellationToken cancellationToken = default)
    {
        query.Goal = Math.Clamp(query.Goal, 1, 100_000);
        query.MinImages = Math.Clamp(query.MinImages, 1, 100_000);
        var modalities = AdminData.Clean(query.Modality);
        var specialities = AdminData.Clean(query.Speciality);
        var bodyRegions = AdminData.Clean(query.BodyRegion);
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var specialists = people.All.Where(person => person.Role == "Professional" && person.HasAccess).ToList();
        var combinations = (await ImageFactsAsync(cancellationToken)).Where(image => image.EligibleFor(false))
            .Where(image => (modalities.Length == 0 || modalities.Contains(image.Modality))
                && (specialities.Length == 0 || specialities.Contains(image.Speciality))
                && (bodyRegions.Length == 0 || bodyRegions.Contains(image.BodyRegion)))
            .GroupBy(image => (image.Modality, image.Speciality, image.BodyRegion))
            .Where(group => group.Count() >= query.MinImages)
            .Select(group =>
            {
                var done = group.Count(image => image.IsAnnotated);
                var inProgress = group.Count(image => !image.IsAnnotated && image.SpecialistHolder != null);
                // Approved specialists whose current selection includes this combination.
                var who = specialists.Where(person => person.Filters.Matches(group.Key.Speciality, group.Key.BodyRegion, group.Key.Modality))
                    .Select(person => new PersonRef(person.Id, person.DisplayName, person.Role)).OrderBy(person => person.Name).ToList();
                return new CombinationGap(group.Key.Modality, group.Key.Speciality, group.Key.BodyRegion, group.Count(), done, inProgress,
                    group.Count() - done - inProgress, Math.Min(query.Goal, group.Count()), who);
            }).ToList();

        var balance = new Dictionary<string, IReadOnlyList<CategoryBalance>>
        {
            ["Modality"] = Balance(combinations, item => item.Modality),
            ["Speciality"] = Balance(combinations, item => item.Speciality),
            ["Body region"] = Balance(combinations, item => item.BodyRegion)
        };
        var ranked = combinations.Where(item => query.All || item.Behind)
            .OrderBy(item => item.Coverage).ThenByDescending(item => item.Shortfall).ThenByDescending(item => item.Open)
            .ThenBy(item => item.Modality).ThenBy(item => item.Speciality).ThenBy(item => item.BodyRegion).ToList();
        return new AnalysisResult(query, combinations.Sum(item => item.Images), combinations.Sum(item => item.Done), combinations.Count,
            combinations.Count(item => item.Done == 0), combinations.Count(item => item.Behind),
            combinations.Count(item => item.Behind && item.Specialists.Count == 0), combinations.Sum(item => item.Shortfall), ranked, balance);
    }

    // One category's values across their combinations, least covered first. A value is far behind when nothing is
    // annotated there yet, or when it reached less than half the median coverage of its category.
    private static IReadOnlyList<CategoryBalance> Balance(IEnumerable<CombinationGap> combinations, Func<CombinationGap, string> key)
    {
        var values = combinations.GroupBy(key).Select(group => new CategoryBalance(group.Key, group.Sum(item => item.Images),
            group.Sum(item => item.Done), group.Sum(item => item.Open), group.Count(), group.Count(item => item.Behind),
            group.Sum(item => item.Goal), group.Sum(item => item.Shortfall))).ToList();
        if (values.Count == 0) return values;
        var coverages = values.Select(item => item.Coverage).Order().ToList();
        var median = coverages.Count % 2 == 1 ? coverages[coverages.Count / 2] : (coverages[coverages.Count / 2 - 1] + coverages[coverages.Count / 2]) / 2;
        return values.Select(item => item with { FarBehind = item.Shortfall > 0 && (item.Done == 0 || item.Coverage < median / 2) })
            .OrderBy(item => item.Coverage).ThenByDescending(item => item.Shortfall).ThenBy(item => item.Value).ToList();
    }

    /// <summary>
    /// A participant's work by combination of modality, speciality and body region, within the categories the study team
    /// chose on their page (their own selection when none are chosen).
    /// </summary>
    public async Task<ParticipantBreakdown> GetParticipantBreakdownAsync(ParticipantDetail detail, string[]? modality, string[]? speciality,
        string[]? bodyRegion, CancellationToken cancellationToken = default)
    {
        var person = detail.Row.Person;
        var modalities = AdminData.Clean(modality);
        var specialities = AdminData.Clean(speciality);
        var bodyRegions = AdminData.Clean(bodyRegion);
        var theirs = modalities.Length == 0 && specialities.Length == 0 && bodyRegions.Length == 0;
        if (theirs) (modalities, specialities, bodyRegions) = (person.Filters.Modalities, person.Filters.Specialities, person.Filters.BodyRegions);
        var complete = detail.Work.Where(item => item.Complete).Select(item => item.ImageId).ToHashSet();
        var started = detail.Work.Where(item => !item.Complete && !item.Skipped).Select(item => item.ImageId).ToHashSet();
        var skipped = await SkippedAsync(person, cancellationToken);
        var rows = (await ImageFactsAsync(cancellationToken)).Where(image => image.EligibleFor(person.IsStudent))
            .Where(image => (modalities.Length == 0 || modalities.Contains(image.Modality))
                && (specialities.Length == 0 || specialities.Contains(image.Speciality))
                && (bodyRegions.Length == 0 || bodyRegions.Contains(image.BodyRegion)))
            .GroupBy(image => (image.Modality, image.Speciality, image.BodyRegion))
            .Select(group =>
            {
                var inSelection = person.Filters.Matches(group.Key.Speciality, group.Key.BodyRegion, group.Key.Modality);
                var done = group.Count(image => complete.Contains(image.Id));
                return new ParticipantCombination(group.Key.Modality, group.Key.Speciality, group.Key.BodyRegion, group.Count(), done,
                    group.Count(image => !complete.Contains(image.Id) && started.Contains(image.Id) && !image.DoneFor(person.IsStudent)),
                    group.Count(image => image.DoneFor(person.IsStudent) && !complete.Contains(image.Id)),
                    // An image whose terms they all answered counts as theirs done, even before they move on from it.
                    inSelection && person.HasAccess ? group.Count(image => image.OpenFor(person, skipped) && !complete.Contains(image.Id)) : 0,
                    group.Count(image => !image.DoneFor(person.IsStudent) && image.HolderFor(person.IsStudent) == null),
                    inSelection);
            })
            .OrderBy(item => item.Modality).ThenBy(item => item.Speciality).ThenBy(item => item.BodyRegion).ToList();
        return new ParticipantBreakdown(theirs, modalities, specialities, bodyRegions, rows);
    }

    /// <summary>
    /// The order the study team set for a participant's images, with how far they are in each step and what each step
    /// still holds for them. Counted exactly as the claim of their next image counts (<see cref="ParticipantPriority.Credit"/>).
    /// </summary>
    public async Task<IReadOnlyList<PriorityRow>> GetPrioritiesAsync(Person person, CancellationToken cancellationToken = default)
    {
        var steps = await context.ParticipantPriorities.AsNoTracking().Where(step => step.UserId == person.Id)
            .OrderBy(step => step.Position).ThenBy(step => step.Id).ToListAsync(cancellationToken);
        if (steps.Count == 0) return [];
        var credit = ParticipantPriority.Credit(steps, await ImageOrderProgress.CompletedAsync(context, person.Email, person.IsStudent, cancellationToken));
        var skipped = await SkippedAsync(person, cancellationToken);
        var open = (await ImageFactsAsync(cancellationToken))
            .Where(image => image.EligibleFor(person.IsStudent) && image.Matches(person) && image.OpenFor(person, skipped)).ToList();
        var current = false;
        return steps.Select((step, index) =>
        {
            var left = person.HasAccess ? open.Count(image => step.Fits(image.Modality, image.Speciality, image.BodyRegion)) : 0;
            var inSelection = Overlaps(step, person.Filters);
            var isCurrent = !current && person.HasAccess && inSelection && left > 0 && !step.Reached(credit);
            current |= isCurrent;
            return new PriorityRow(step.Id, index + 1, step.Modalities, step.Specialities, step.BodyRegions, step.Count,
                credit.GetValueOrDefault(step.Id), left, inSelection, isCurrent);
        }).ToList();
    }

    // A step can only give images within the participant's own selection: in each category it names, at least one value
    // must be one they chose.
    private static bool Overlaps(ParticipantPriority step, ImageSelectionFilters filters) => filters.HasSelection
        && Shares(step.Modalities, filters.Modalities) && Shares(step.Specialities, filters.Specialities) && Shares(step.BodyRegions, filters.BodyRegions);

    private static bool Shares(string[] step, string[] theirs) => step.Length == 0 || theirs.Length == 0 || step.Intersect(theirs).Any();

    private async Task<HashSet<int>> SkippedAsync(Person person, CancellationToken cancellationToken) => person.IsStudent ? []
        : (await context.ImageSkips.AsNoTracking().Where(skip => skip.UserId == person.Id).Select(skip => skip.MedDataId)
            .ToListAsync(cancellationToken)).ToHashSet();

    public async Task<Paged<ResponseRow>> GetResponsesAsync(ResponseQuery query, CancellationToken cancellationToken = default)
    {
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var annotatorEmail = people.ById(query.AnnotatorId)?.Email;
        if (query.AnnotatorId != null && annotatorEmail == null) return new Paged<ResponseRow>([], 1, PageSize, 0);

        if (query.IsStudent)
        {
            if (query.Completeness == Completeness.IncompleteOnly) return new Paged<ResponseRow>([], 1, PageSize, 0);
            var groups = FilterStudent(context.AnnotatedByStudentsMedDatas.AsNoTracking(), query, annotatorEmail);
            var total = await groups.CountAsync(cancellationToken);
            var page = ClampPage(query.Page, total);
            var rows = await groups.OrderByDescending(item => item.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
            return new Paged<ResponseRow>(rows.Select(item =>
            {
                var person = people.ByEmail(item.Email);
                return new ResponseRow(item.Id, true, item.MedDataId, item.TextualAnnotation, null, null, null, !string.IsNullOrWhiteSpace(item.Coordinates),
                    null, null, item.CreatedAt, person?.Id, person?.DisplayName ?? "Removed account", true, item.Speciality, item.Modality);
            }).ToList(), page, PageSize, total);
        }

        var answers = FilterSpecialist(context.AnnotatedMedDatas.AsNoTracking(), query, annotatorEmail);
        var completeSets = await AdminData.LoadCompleteSetsAsync(context, cancellationToken);
        List<int> pageIds;
        int count, currentPage;
        if (query.Completeness == Completeness.All)
        {
            count = await answers.CountAsync(cancellationToken);
            currentPage = ClampPage(query.Page, count);
            pageIds = await answers.OrderByDescending(item => item.Id).Skip((currentPage - 1) * PageSize).Take(PageSize)
                .Select(item => item.Id).ToListAsync(cancellationToken);
        }
        else
        {
            // Completeness depends on every answer in a set, so filter on light keys and page in memory.
            var keys = await answers.OrderByDescending(item => item.Id).Select(item => new { item.Id, item.MedDataId, item.Email })
                .ToListAsync(cancellationToken);
            var wanted = query.Completeness == Completeness.CompleteOnly;
            var matching = keys.Where(key => completeSets.Contains((key.MedDataId, AdminData.Normalize(key.Email))) == wanted)
                .Select(key => key.Id).ToList();
            count = matching.Count;
            currentPage = ClampPage(query.Page, count);
            pageIds = matching.Skip((currentPage - 1) * PageSize).Take(PageSize).ToList();
        }
        var pageRows = await context.AnnotatedMedDatas.AsNoTracking().Where(item => pageIds.Contains(item.Id))
            .OrderByDescending(item => item.Id).ToListAsync(cancellationToken);
        return new Paged<ResponseRow>(pageRows.Select(item =>
        {
            var person = people.ByEmail(item.Email);
            var (first, drawing) = ResponseTimings.Parse(item.Timestamps);
            return new ResponseRow(item.Id, false, item.MedDataId, item.ExtractedKeyword, item.PressedButton, item.Comment, item.TechnicalProblem,
                !string.IsNullOrWhiteSpace(item.BoxCoordinates), first, drawing, item.CreatedAt, person?.Id,
                person?.DisplayName ?? "Removed account", completeSets.Contains((item.MedDataId, AdminData.Normalize(item.Email))),
                item.Speciality, item.Modality);
        }).ToList(), currentPage, PageSize, count);
    }

    public async Task<Paged<FullCase>> GetFullDataAsync(FullDataQuery query, CancellationToken cancellationToken = default)
    {
        var cases = FullData.Cases(context, query);
        var total = await cases.CountAsync(cancellationToken);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)FullData.PageSize)));
        var ids = await cases.OrderBy(image => image.Id).Skip((page - 1) * FullData.PageSize).Take(FullData.PageSize)
            .Select(image => image.Id).ToListAsync(cancellationToken);
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        return new Paged<FullCase>(await FullData.LoadAsync(context, ids, people, cancellationToken), page, FullData.PageSize, total);
    }

    /// <summary>The stored mask of one annotation: kind is term, custom or student.</summary>
    public async Task<string?> GetPixelMaskAsync(string? kind, int id, CancellationToken cancellationToken = default) => kind switch
    {
        ResultsExportService.TermMask => await context.AnnotatedMedDatas.AsNoTracking().Where(item => item.Id == id).Select(item => item.PixelMask).SingleOrDefaultAsync(cancellationToken),
        ResultsExportService.CustomMask => await context.CustomAnnotations.AsNoTracking().Where(item => item.Id == id).Select(item => item.PixelMask).SingleOrDefaultAsync(cancellationToken),
        ResultsExportService.StudentMask => await context.AnnotatedByStudentsMedDatas.AsNoTracking().Where(item => item.Id == id).Select(item => item.PixelMask).SingleOrDefaultAsync(cancellationToken),
        _ => null
    };

    public async Task<Paged<AdminActionRow>> GetActionsAsync(int page, CancellationToken cancellationToken = default)
    {
        var total = await context.AdminActions.CountAsync(cancellationToken);
        page = ClampPage(page, total);
        var rows = await context.AdminActions.AsNoTracking().OrderByDescending(action => action.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var adminIds = rows.Select(row => row.AdminUserId).OfType<string>().Distinct().ToList();
        var admins = await context.Users.AsNoTracking().Where(user => adminIds.Contains(user.Id))
            .Select(user => new { user.Id, user.Email }).ToDictionaryAsync(user => user.Id, user => user.Email ?? "Admin", cancellationToken);
        return new Paged<AdminActionRow>(rows.Select(row => new AdminActionRow(row.Id, row.At,
            row.AdminUserId == null ? "Automatic" : admins.GetValueOrDefault(row.AdminUserId, "Removed admin"),
            row.Action, row.MedDataId, people.Ref(row.TargetUserId), row.Details)).ToList(), page, PageSize, total);
    }

    /// <summary>Problem reports, newest first: open ones only, or all of them including resolved ones.</summary>
    public async Task<Paged<ProblemRow>> GetProblemsAsync(bool includeResolved, int page, CancellationToken cancellationToken = default)
    {
        var reports = context.ProblemReports.AsNoTracking().Where(report => includeResolved || report.ResolvedAt == null);
        var total = await reports.CountAsync(cancellationToken);
        page = ClampPage(page, total);
        var rows = await reports.OrderByDescending(report => report.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var resolverIds = rows.Select(row => row.ResolvedByUserId).OfType<string>().Distinct().ToList();
        var resolvers = await context.Users.AsNoTracking().Where(user => resolverIds.Contains(user.Id))
            .Select(user => new { user.Id, user.Email }).ToDictionaryAsync(user => user.Id, user => user.Email ?? "Admin", cancellationToken);
        return new Paged<ProblemRow>(rows.Select(row => new ProblemRow(row.Id, row.CreatedAt, row.Kind, row.Message, row.Term, row.MedDataId,
            people.Ref(row.UserId), row.Details, row.ResolvedAt,
            row.ResolvedByUserId == null ? null : resolvers.GetValueOrDefault(row.ResolvedByUserId, "Removed admin"))).ToList(), page, PageSize, total);
    }

    public async Task<ProblemSummary> GetProblemSummaryAsync(CancellationToken cancellationToken = default)
    {
        var since = DateTime.UtcNow.AddHours(-24);
        return new ProblemSummary(
            await context.ProblemReports.CountAsync(report => report.ResolvedAt == null, cancellationToken),
            await context.ProblemReports.CountAsync(report => report.CreatedAt >= since, cancellationToken));
    }

    // Specialists' verdicts per label, and the values they added that are not in the study's lists, for the team to review.
    public async Task<MetadataCheckSummary> GetMetadataCheckSummaryAsync(CancellationToken cancellationToken = default)
    {
        var counts = await context.MetadataChecks.AsNoTracking().GroupBy(check => new { check.Field, check.Verdict })
            .Select(group => new { group.Key.Field, group.Key.Verdict, Count = group.Count() }).ToListAsync(cancellationToken);
        int Count(string field, string verdict) => counts.Where(item => item.Field == field && item.Verdict == verdict).Sum(item => item.Count);
        var added = await context.MetadataChecks.AsNoTracking().Where(check => check.IsNewValue && check.CorrectedValue != null)
            .GroupBy(check => new { check.Field, check.CorrectedValue })
            .Select(group => new { group.Key.Field, Value = group.Key.CorrectedValue!, Uses = group.Count() }).ToListAsync(cancellationToken);
        var photo = MetadataCheck.Photo.ToLower();
        var photoImages = await context.MetadataChecks.AsNoTracking()
            .Where(check => check.Field == MetadataCheck.Modality && check.Verdict == MetadataCheck.Corrected
                && check.CorrectedValue != null && check.CorrectedValue.Trim().ToLower() == photo)
            .Select(check => check.MedDataId).Distinct().CountAsync(cancellationToken);
        return new MetadataCheckSummary(
            MetadataCheck.Fields.Select(field => new MetadataFieldSummary(field, Count(field, MetadataCheck.Correct),
                Count(field, MetadataCheck.Corrected), Count(field, MetadataCheck.CannotTell))).ToList(),
            added.OrderBy(item => Array.IndexOf(MetadataCheck.Fields, item.Field)).ThenBy(item => item.Value, StringComparer.OrdinalIgnoreCase)
                .Select(item => new AddedMetadataValue(item.Field, item.Value, item.Uses)).ToList(),
            photoImages);
    }

    internal static IQueryable<AnnotatedMedData> FilterSpecialist(IQueryable<AnnotatedMedData> answers, ResponseQuery query, string? annotatorEmail)
    {
        if (annotatorEmail != null) answers = answers.Where(item => item.Email == annotatorEmail);
        if (!string.IsNullOrWhiteSpace(query.Button)) answers = answers.Where(item => item.PressedButton == query.Button);
        if (!string.IsNullOrWhiteSpace(query.Term))
        {
            var term = query.Term.Trim().ToLower();
            answers = answers.Where(item => (item.ExtractedKeyword != null && item.ExtractedKeyword.ToLower().Contains(term))
                || (item.Comment != null && item.Comment.ToLower().Contains(term))
                || (item.TechnicalProblem != null && item.TechnicalProblem.ToLower().Contains(term)));
        }
        var (from, to) = DateRange(query);
        if (from != null) answers = answers.Where(item => item.CreatedAt >= from);
        if (to != null) answers = answers.Where(item => item.CreatedAt < to);
        if (!string.IsNullOrWhiteSpace(query.Speciality)) answers = answers.Where(item => item.Speciality != null && item.Speciality.Trim().ToLower() == query.Speciality);
        if (!string.IsNullOrWhiteSpace(query.Modality)) answers = answers.Where(item => item.Modality != null && item.Modality.Trim().ToLower() == query.Modality);
        if (!string.IsNullOrWhiteSpace(query.BodyRegion)) answers = answers.Where(item => item.BodyRegion != null && item.BodyRegion.Trim().ToLower() == query.BodyRegion);
        return answers;
    }

    internal static IQueryable<AnnotatedByStudentsMedData> FilterStudent(IQueryable<AnnotatedByStudentsMedData> groups, ResponseQuery query, string? annotatorEmail)
    {
        if (annotatorEmail != null) groups = groups.Where(item => item.Email == annotatorEmail);
        if (!string.IsNullOrWhiteSpace(query.Term))
        {
            var term = query.Term.Trim().ToLower();
            groups = groups.Where(item => item.TextualAnnotation != null && item.TextualAnnotation.ToLower().Contains(term));
        }
        var (from, to) = DateRange(query);
        if (from != null) groups = groups.Where(item => item.CreatedAt >= from);
        if (to != null) groups = groups.Where(item => item.CreatedAt < to);
        if (!string.IsNullOrWhiteSpace(query.Speciality)) groups = groups.Where(item => item.Speciality != null && item.Speciality.Trim().ToLower() == query.Speciality);
        if (!string.IsNullOrWhiteSpace(query.Modality)) groups = groups.Where(item => item.Modality != null && item.Modality.Trim().ToLower() == query.Modality);
        if (!string.IsNullOrWhiteSpace(query.BodyRegion)) groups = groups.Where(item => item.BodyRegion != null && item.BodyRegion.Trim().ToLower() == query.BodyRegion);
        return groups;
    }

    // Date filters are whole UTC days; "to" includes its day. PostgreSQL needs UTC values for timestamptz.
    private static (DateTime? From, DateTime? To) DateRange(ResponseQuery query) => (
        query.From is { } from ? DateTime.SpecifyKind(from.Date, DateTimeKind.Utc) : null,
        query.To is { } to ? DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Utc) : null);

    private static IQueryable<MedData> FilterCategories(IQueryable<MedData> images, string[] specialities, string[] modalities, string[] bodyRegions)
    {
        if (specialities.Length > 0) images = images.Where(image => image.Speciality != null && specialities.Contains(image.Speciality.Trim().ToLower()));
        if (modalities.Length > 0) images = images.Where(image => image.Modality != null && modalities.Contains(image.Modality.Trim().ToLower()));
        if (bodyRegions.Length > 0) images = images.Where(image => image.BodyRegion != null && bodyRegions.Contains(image.BodyRegion.Trim().ToLower()));
        return images;
    }

    // Removed images are out of the study, so progress, reach and "left for them" all ignore them.
    private async Task<List<ImageFact>> ImageFactsAsync(CancellationToken cancellationToken) =>
        (await context.MedDatas.AsNoTracking().Where(image => image.ExcludedAt == null).Select(image => new
        {
            image.Id, image.Speciality, image.Modality, image.BodyRegion,
            HasUrl = image.ImageUrl != null && image.ImageUrl.Trim() != "",
            HasKeyword = image.MedDataKeywords!.Any(keyword => keyword.Keyword != null && keyword.Keyword.Trim() != ""),
            image.IsAnnotated, image.IsAnnotatedByStudent, image.LockedByUserId, image.LockedByStudentUserId, image.LockedAt, image.StudentLockedAt
        }).ToListAsync(cancellationToken)).Select(image => new ImageFact(image.Id, AdminData.Normalize(image.Speciality),
            AdminData.Normalize(image.Modality), AdminData.Normalize(image.BodyRegion), image.HasUrl, image.HasKeyword, image.IsAnnotated,
            image.IsAnnotatedByStudent, image.LockedByUserId, image.LockedByStudentUserId, image.LockedAt, image.StudentLockedAt)).ToList();

    private static int OpenImagesFor(Person person, IEnumerable<ImageFact> images) => images.Count(image =>
        image.EligibleFor(person.IsStudent) && image.Matches(person)
        && (person.IsStudent
            ? !image.IsAnnotatedByStudent && (image.StudentHolder == null || image.StudentHolder == person.Id)
            : !image.IsAnnotated && (image.SpecialistHolder == null || image.SpecialistHolder == person.Id)));

    private static RoleProgress Progress(IReadOnlyCollection<ImageFact> images, bool student)
    {
        var eligible = images.Count(image => image.EligibleFor(student));
        var done = images.Count(image => student ? image.IsAnnotatedByStudent : image.IsAnnotated);
        var inProgress = images.Count(image => student
            ? !image.IsAnnotatedByStudent && image.StudentHolder != null
            : !image.IsAnnotated && image.SpecialistHolder != null);
        return new RoleProgress(eligible, done, inProgress, Math.Max(0, eligible - done - inProgress));
    }

    private static IReadOnlyList<CategoryProgress> Categories(IEnumerable<ImageFact> images, Func<ImageFact, string> key) =>
        images.GroupBy(image => key(image).Length > 0 ? key(image) : "(missing)")
            .Select(group => new CategoryProgress(group.Key, group.Count(), Progress(group.ToList(), false), Progress(group.ToList(), true)))
            .OrderBy(item => item.Value, StringComparer.OrdinalIgnoreCase).ToList();

    private static IReadOnlyList<ActivityBucket> Hourly(IEnumerable<DateTime> specialist, IEnumerable<DateTime> student)
    {
        static DateTime Hour(DateTime value) =>
            new(value.Year, value.Month, value.Day, value.Hour, 0, 0, DateTimeKind.Utc);
        var specialistHours = specialist.GroupBy(Hour).ToDictionary(group => group.Key, group => group.Count());
        var studentHours = student.GroupBy(Hour).ToDictionary(group => group.Key, group => group.Count());
        return specialistHours.Keys.Union(studentHours.Keys).Order()
            .Select(hour => new ActivityBucket(hour, specialistHours.GetValueOrDefault(hour), studentHours.GetValueOrDefault(hour))).ToList();
    }

    private static readonly (double Upper, string Label)[] SecondBins =
        [(5, "< 5 s"), (10, "5–10 s"), (20, "10–20 s"), (30, "20–30 s"), (60, "30–60 s"), (120, "1–2 min"), (300, "2–5 min"), (double.MaxValue, "5 min +")];

    private static IReadOnlyList<HistogramBin> Histogram(IEnumerable<double> seconds)
    {
        var counts = new int[SecondBins.Length];
        foreach (var value in seconds)
            counts[Array.FindIndex(SecondBins, bin => value < bin.Upper)]++;
        return SecondBins.Select((bin, index) => new HistogramBin(bin.Label, counts[index])).ToList();
    }

    private LockState StateOf(DateTime? lastActivity, DateTime now) =>
        lastActivity == null || now - lastActivity > options.StaleAfter ? LockState.Stale
        : now - lastActivity > ActiveWindow ? LockState.Idle
        : LockState.Active;

    private static DateTime? Latest(DateTime? first, DateTime? second) =>
        first == null ? second : second == null ? first : first > second ? first : second;

    private static LockHolder? Holder(People people, string? userId, DateTime? lockedAt)
    {
        if (userId == null) return null;
        var person = people.ById(userId);
        return new LockHolder(userId, person?.DisplayName ?? "Removed account", person?.Email, lockedAt);
    }

    private static int ClampPage(int page, int total) => Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PageSize)));

    private sealed record ImageFact(
        int Id, string Speciality, string Modality, string BodyRegion, bool HasUrl, bool HasKeyword, bool IsAnnotated,
        bool IsAnnotatedByStudent, string? SpecialistHolder, string? StudentHolder, DateTime? LockedAt, DateTime? StudentLockedAt)
    {
        // Mirrors the claim query: a URL is always needed, and specialists also need at least one term.
        public bool EligibleFor(bool student) => HasUrl && (student || HasKeyword);

        public bool Matches(Person person) => person.Filters.Matches(Speciality, BodyRegion, Modality);

        public bool DoneFor(bool student) => student ? IsAnnotatedByStudent : IsAnnotated;

        public string? HolderFor(bool student) => student ? StudentHolder : SpecialistHolder;

        // Could still be given to this person: not done for their role, free or already theirs, and not skipped by them.
        public bool OpenFor(Person person, HashSet<int> skipped) => !DoneFor(person.IsStudent)
            && (HolderFor(person.IsStudent) == null || HolderFor(person.IsStudent) == person.Id) && !skipped.Contains(Id);

    }
}
