using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services.Admin;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Infrastructure.Services;

/// <summary>Annotated and remaining images, terms (one per image and term) and different terms.</summary>
public sealed record ProgressFigures(int ImagesDone, int ImagesLeft, int TermsDone, int TermsLeft, int UniqueTermsDone, int UniqueTermsLeft);

/// <summary>
/// What a specialist's Progress window shows (requested 2027-01-02): their saved answers per hour (UTC, grouped into
/// local days in the browser, as on the Overview), their own figures, and the whole study's figures and progress by
/// category exactly as the Overview counts them.
/// </summary>
public sealed record AnnotatorProgress(
    IReadOnlyList<ActivityBucket> Activity,
    ProgressFigures You,
    ProgressFigures Study,
    IReadOnlyDictionary<string, IReadOnlyList<CategoryProgress>> Categories,
    DateTime StudyAsOf);

/// <summary>
/// Builds <see cref="AnnotatorProgress"/>. The person's own figures:
/// <list type="bullet">
/// <item>images: those where they answered every term (as on the study team's participant page);</item>
/// <item>terms: the image-and-term pairs they answered, with any answer (outline, not visible or uncertain);</item>
/// <item>different terms: the distinct term texts among those (case and outer spaces ignored);</item>
/// <item>left: the images still open to them in their filters, the terms on them nobody has answered yet, and the
/// distinct texts among those terms.</item>
/// </list>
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

        return new AnnotatorProgress(activity, you, study, overview.Categories, overview.GeneratedAt);
    }

    private static DateTime HourStart(DateTime at)
    {
        var utc = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at;
        return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);
    }
}
