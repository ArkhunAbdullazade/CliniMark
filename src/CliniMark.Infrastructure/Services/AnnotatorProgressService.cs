using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services.Admin;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Infrastructure.Services;

/// <summary>Annotated and remaining images, terms (one per image and term) and distinct terms.</summary>
public sealed record ProgressFigures(int ImagesDone, int ImagesLeft, int TermsDone, int TermsLeft, int UniqueTermsDone, int UniqueTermsLeft);

/// <summary>
/// What a specialist's Progress window shows (requested 2027-01-02): their saved answers per hour (UTC, grouped into
/// local days in the browser, as on the Overview), their own figures, the image order the study team set for them
/// (read-only, as on their admin participant page), and the whole study's figures and progress by category exactly as
/// the Overview counts them.
/// </summary>
public sealed record AnnotatorProgress(
    IReadOnlyList<ActivityBucket> Activity,
    ProgressFigures You,
    IReadOnlyList<PriorityRow> ImageOrder,
    ProgressFigures Study,
    IReadOnlyDictionary<string, IReadOnlyList<CategoryProgress>> Categories,
    DateTime StudyAsOf);

/// <summary>
/// Builds <see cref="AnnotatorProgress"/>. The person's own figures:
/// <list type="bullet">
/// <item>images: those where they answered every term (as on the study team's participant page);</item>
/// <item>terms: the image-and-term pairs they answered, with any answer (outline, not visible or uncertain);</item>
/// <item>distinct terms: the distinct term texts among those (case and outer spaces ignored);</item>
/// <item>left: the images still open to them in their filters, the terms on them nobody has answered yet, and the
/// distinct texts among those terms.</item>
/// </list>
/// Their image order is the admin participant page's (<see cref="AdminQueryService.GetPrioritiesAsync"/>), shown
/// without any way to change it.
/// The study's figures come from the Overview (images done of those specialists can annotate) and the Medical terms
/// page with no filter (terms and different terms answered by any specialist), both cached for a minute. Nothing here
/// names or compares another participant.
/// </summary>
public sealed class AnnotatorProgressService(MedDataDbContext context, IMedDataRepository images, AdminQueryService queries)
{
    public async Task<AnnotatorProgress?> GetAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await context.Users.AsNoTracking().FirstOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user == null || string.IsNullOrWhiteSpace(user.Email)) return null;
        var email = user.Email;

        var answers = await context.AnnotatedMedDatas.AsNoTracking().Where(answer => answer.Email == email)
            .Select(answer => new { answer.MedDataId, answer.ExtractedKeyword, answer.CreatedAt }).ToListAsync(cancellationToken);
        var activity = answers.Where(answer => answer.CreatedAt != null)
            .GroupBy(answer => HourStart(answer.CreatedAt!.Value))
            .OrderBy(group => group.Key)
            .Select(group => new ActivityBucket(group.Key, group.Count(), 0)).ToList();
        var pairs = answers.Where(answer => !string.IsNullOrWhiteSpace(answer.ExtractedKeyword))
            .Select(answer => (answer.MedDataId, Term: AdminData.Normalize(answer.ExtractedKeyword))).Distinct().ToList();
        var completed = await ImageOrderProgress.CompletedAsync(context, email, false, cancellationToken);

        var filters = ImageSelectionFilters.Parse(user.Speciality, user.BodyRegion, user.ImageModality);
        var (imagesLeft, openTerms) = await images.RemainingForAsync(filters, userId);
        var you = new ProgressFigures(completed.Count, imagesLeft, pairs.Count, openTerms.Count,
            pairs.Select(pair => pair.Term).Distinct().Count(), openTerms.Select(term => term.Term).Distinct().Count());

        var overview = await queries.GetOverviewAsync(false, cancellationToken);
        var terms = await queries.GetTermTotalsAsync(cancellationToken);
        var study = new ProgressFigures(overview.Specialist.Done, Math.Max(0, overview.Specialist.Eligible - overview.Specialist.Done),
            terms.AnsweredPairs, Math.Max(0, terms.Pairs - terms.AnsweredPairs), terms.Annotated, terms.NotYet);

        var people = await AdminData.LoadPeopleAsync(context, cancellationToken);
        var person = people.All.FirstOrDefault(item => item.Id == userId);
        IReadOnlyList<PriorityRow> order = person == null ? [] : await queries.GetPrioritiesAsync(person, cancellationToken);

        return new AnnotatorProgress(activity, you, order, study, overview.Categories, overview.GeneratedAt);
    }

    /// <summary>
    /// The annotation page header's "Progress: M/N" (requested 2027-01-02): M is the images they completed, counted as
    /// in the window; N is M plus the images still open to them in their current filters, as the system finds them.
    /// </summary>
    public async Task<(int Done, int Total)> CountsAsync(User user, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return (0, 0);
        var done = (await ImageOrderProgress.CompletedAsync(context, user.Email, false, cancellationToken)).Count;
        var left = await images.CountAvailableAsync(ImageSelectionFilters.Parse(user.Speciality, user.BodyRegion, user.ImageModality), false, user.Id);
        return (done, done + left);
    }

    private static DateTime HourStart(DateTime at)
    {
        var utc = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at;
        return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);
    }
}
