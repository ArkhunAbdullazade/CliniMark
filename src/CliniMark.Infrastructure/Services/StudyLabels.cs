using CliniMark.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Infrastructure.Services;

/// <summary>Filter values are stored in lower case; these show them as the dataset writes them.</summary>
public static class StudyLabels
{
    public static async Task<IReadOnlyDictionary<string, string>> LoadAsync(MedDataDbContext context, CancellationToken cancellationToken = default)
    {
        var known = await context.MedDatas.AsNoTracking().Select(image => image.Modality).Distinct()
            .Concat(context.MedDatas.AsNoTracking().Select(image => image.Speciality).Distinct())
            .Concat(context.MedDatas.AsNoTracking().Select(image => image.BodyRegion).Distinct()).ToListAsync(cancellationToken);
        return known.Where(value => !string.IsNullOrWhiteSpace(value)).GroupBy(value => value!.Trim().ToLowerInvariant())
            .ToDictionary(group => group.Key, group => group.First()!.Trim());
    }

    /// <summary>"ct,x-ray" as "CT, X-ray"; null when nothing is stored.</summary>
    public static string? Format(string? stored, IReadOnlyDictionary<string, string> labels)
    {
        var values = (stored ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return values.Length == 0 ? null : string.Join(", ", values.Select(value => labels.GetValueOrDefault(value.ToLowerInvariant(), value)));
    }
}
