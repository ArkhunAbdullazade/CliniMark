using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Infrastructure.Repositories;

/// <summary>
/// The images a participant completed, for counting the steps of their image order. Both the claim of a new image and
/// the admin's participant page use this, so the count the admin sees is the count that decides the next image.
/// </summary>
public static class ImageOrderProgress
{
    /// <summary>
    /// Specialists: images where they answered every term (as on the admin's participant page), completed at their last
    /// save there. Students: images where they saved a group, at their last save there.
    /// </summary>
    public static async Task<List<CompletedImage>> CompletedAsync(MedDataDbContext context, string? email, bool isStudent,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return [];
        Dictionary<int, DateTime> completedAt;
        if (isStudent)
        {
            completedAt = (await context.AnnotatedByStudentsMedDatas.AsNoTracking().Where(group => group.Email == email)
                    .GroupBy(group => group.MedDataId).Select(group => new { Id = group.Key, Last = group.Max(item => item.CreatedAt) })
                    .ToListAsync(cancellationToken))
                .ToDictionary(item => item.Id, item => item.Last ?? DateTime.MinValue);
        }
        else
        {
            var answers = await context.AnnotatedMedDatas.AsNoTracking().Where(answer => answer.Email == email)
                .Select(answer => new { answer.MedDataId, answer.ExtractedKeyword, answer.CreatedAt }).ToListAsync(cancellationToken);
            var ids = answers.Select(answer => answer.MedDataId).Distinct().ToList();
            var terms = (await context.MedDataKeywords.AsNoTracking()
                    .Where(keyword => ids.Contains(keyword.MedDataId) && keyword.Keyword != null && keyword.Keyword.Trim() != "")
                    .Select(keyword => new { keyword.MedDataId, keyword.Keyword }).ToListAsync(cancellationToken))
                .GroupBy(keyword => keyword.MedDataId).ToDictionary(group => group.Key, group => group.Select(item => item.Keyword!.Trim()).ToHashSet());
            completedAt = answers.GroupBy(answer => answer.MedDataId)
                .Where(group => terms.TryGetValue(group.Key, out var all) && all.Count > 0
                    && all.IsSubsetOf(group.Select(answer => answer.ExtractedKeyword?.Trim() ?? "")))
                .ToDictionary(group => group.Key, group => group.Max(answer => answer.CreatedAt) ?? DateTime.MinValue);
        }
        if (completedAt.Count == 0) return [];
        var keys = completedAt.Keys.ToList();
        return (await context.MedDatas.AsNoTracking().Where(image => keys.Contains(image.Id))
                .Select(image => new { image.Id, image.Modality, image.Speciality, image.BodyRegion }).ToListAsync(cancellationToken))
            .Select(image => new CompletedImage(image.Id, image.Modality, image.Speciality, image.BodyRegion, completedAt[image.Id])).ToList();
    }
}
