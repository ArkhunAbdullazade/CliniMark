using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services.Admin;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Infrastructure.Services;

/// <summary>A specialist's "Your progress" panel in the annotation app. See <see cref="ParticipantProgressService"/>.</summary>
public sealed record ParticipantProgress(
    int ImagesCompleted, int CompletedThisWeek, int TermsOutlined, int TermsNotVisible, int TermsUncertain, long SecondsSpent,
    int LeftInSelection, IReadOnlyList<WeekCount> Weeks, StudyProgress Study, IReadOnlyList<NeededCombination> MostNeeded)
{
    public int TermsAnswered => TermsOutlined + TermsNotVisible + TermsUncertain;
}

/// <summary>Images a specialist completed in the week starting on Monday <paramref name="Start"/> (UTC).</summary>
public sealed record WeekCount(DateOnly Start, int Images);

/// <summary>
/// The whole study: images specialists can annotate and how many are complete. Clinicians is null below
/// <see cref="ParticipantProgressService.SmallestGroup"/>, so a small number never points at a person.
/// </summary>
public sealed record StudyProgress(int Images, int Done, int? Clinicians, IReadOnlyList<CategoryDone> Modalities);

/// <summary>One value of a category (lower case, as stored) with its images and how many are complete.</summary>
public sealed record CategoryDone(string Value, int Images, int Done);

/// <summary>A combination of the person's selection with few completed images, and how many of its images they could be given now.</summary>
public sealed record NeededCombination(string Modality, string Speciality, string BodyRegion, int Images, int Done, int AvailableToYou);

/// <summary>
/// What a specialist sees about their own work and the study's progress. Their figures are counted as on the study
/// team's participant page: an image is completed when they answered every term; terms are their saved answers by
/// button; time is the time the annotation page measured, plus the estimate for work from before timing began. Nothing
/// here names, ranks or compares another participant.
/// </summary>
public sealed class ParticipantProgressService(MedDataDbContext context, IMedDataRepository images)
{
    public const int WeeksShown = 8;
    public const int MostNeededShown = 5;
    public const int SmallestGroup = 3;

    public async Task<ParticipantProgress?> GetAsync(string userId, DateTime now, CancellationToken cancellationToken = default)
    {
        var user = await context.Users.AsNoTracking().FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user == null || string.IsNullOrWhiteSpace(user.Email)) return null;
        var email = user.Email;

        var completed = await ImageOrderProgress.CompletedAsync(context, email, false, cancellationToken);
        var thisWeek = WeekStart(now);
        var weeks = Enumerable.Range(0, WeeksShown).Select(index => thisWeek.AddDays(-7 * (WeeksShown - 1 - index)))
            .Select(start => new WeekCount(DateOnly.FromDateTime(start),
                completed.Count(image => image.CompletedAt >= start && image.CompletedAt < start.AddDays(7))))
            .ToList();

        var buttons = await context.AnnotatedMedDatas.AsNoTracking().Where(answer => answer.Email == email)
            .GroupBy(answer => answer.PressedButton).Select(group => new { Button = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        int Pressed(string button) => buttons.Where(item => item.Button == button).Sum(item => item.Count);

        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var person = people.All.FirstOrDefault(item => item.Id == userId);
        var seconds = person == null ? 0
            : TimeSpent.Sum((await ParticipantTimes.LoadAsync(context, people, person, cancellationToken)).Select(entry => entry.Time)).TotalSeconds;

        var filters = ImageSelectionFilters.Parse(user.Speciality, user.BodyRegion, user.ImageModality);
        var available = await images.CountAvailableByCombinationAsync(filters, userId);
        var study = await StudyCombinationsAsync(cancellationToken);

        return new ParticipantProgress(completed.Count, completed.Count(image => image.CompletedAt >= thisWeek),
            Pressed(Answers.SaveButton), Pressed(Answers.NotVisibleButton), Pressed(Answers.UncertainButton), seconds,
            available.Sum(item => item.Available), weeks,
            new StudyProgress(study.Sum(item => item.Images), study.Sum(item => item.Done), await CliniciansAsync(people, cancellationToken),
                study.GroupBy(item => item.Modality).Where(group => group.Key.Length > 0)
                    .Select(group => new CategoryDone(group.Key, group.Sum(item => item.Images), group.Sum(item => item.Done)))
                    .OrderBy(item => item.Value, StringComparer.OrdinalIgnoreCase).ToList()),
            MostNeeded(available, study));
    }

    /// <summary>Monday 00:00 UTC of the week holding <paramref name="now"/>.</summary>
    public static DateTime WeekStart(DateTime now)
    {
        var day = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc);
        return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    }

    /// <summary>
    /// Among the combinations of the person's selection that still hold images for them, those furthest from the study
    /// team's goal per combination (the Analysis page's default), then those with the most images left. Listed only when
    /// the selection spans at least two combinations, since a single one gives no choice.
    /// </summary>
    public static IReadOnlyList<NeededCombination> MostNeeded(
        IReadOnlyList<(string Modality, string Speciality, string BodyRegion, int Available)> available, IReadOnlyList<CombinationDone> study)
    {
        if (available.Count(item => item.Available > 0) < 2) return [];
        var byKey = study.ToDictionary(item => (item.Modality, item.Speciality, item.BodyRegion));
        return available.Where(item => item.Available > 0).Select(item =>
            {
                var found = byKey.GetValueOrDefault((item.Modality, item.Speciality, item.BodyRegion));
                return new NeededCombination(item.Modality, item.Speciality, item.BodyRegion,
                    found?.Images ?? item.Available, found?.Done ?? 0, item.Available);
            })
            .OrderBy(item => Math.Min(1, item.Done / (double)Math.Max(1, Math.Min(AnalysisQuery.DefaultGoal, item.Images))))
            .ThenByDescending(item => item.Images - item.Done)
            .ThenBy(item => item.Modality).ThenBy(item => item.Speciality).ThenBy(item => item.BodyRegion)
            .Take(MostNeededShown).ToList();
    }

    /// <summary>One combination of the images specialists can annotate (in the study, with a link and a term).</summary>
    public sealed record CombinationDone(string Modality, string Speciality, string BodyRegion, int Images, int Done);

    private async Task<IReadOnlyList<CombinationDone>> StudyCombinationsAsync(CancellationToken cancellationToken)
    {
        var rows = await context.MedDatas.AsNoTracking()
            .Where(image => image.ExcludedAt == null && image.ImageUrl != null && image.ImageUrl.Trim() != ""
                && image.MedDataKeywords!.Any(keyword => keyword.Keyword != null && keyword.Keyword.Trim() != ""))
            .GroupBy(image => new { image.Modality, image.Speciality, image.BodyRegion })
            .Select(group => new { group.Key.Modality, group.Key.Speciality, group.Key.BodyRegion, Images = group.Count(), Done = group.Count(image => image.IsAnnotated) })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(row => (Modality: AdminData.Normalize(row.Modality), Speciality: AdminData.Normalize(row.Speciality),
                BodyRegion: AdminData.Normalize(row.BodyRegion)))
            .Select(group => new CombinationDone(group.Key.Modality, group.Key.Speciality, group.Key.BodyRegion,
                group.Sum(row => row.Images), group.Sum(row => row.Done)))
            .ToList();
    }

    // Approved specialists who saved at least one answer.
    private async Task<int?> CliniciansAsync(People people, CancellationToken cancellationToken)
    {
        var emails = (await context.AnnotatedMedDatas.AsNoTracking().Where(answer => answer.Email != null)
                .Select(answer => answer.Email!).Distinct().ToListAsync(cancellationToken))
            .Select(AdminData.Normalize).ToHashSet();
        var count = people.All.Count(person => person.Role == "Professional" && person.HasAccess && emails.Contains(AdminData.Normalize(person.Email)));
        return count >= SmallestGroup ? count : null;
    }
}
