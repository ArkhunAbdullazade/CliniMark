using CliniMark.Core.Services;
using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

public class ImagesController(AdminQueryService queries, AssignmentAdminService assignments) : AdminController
{
    public async Task<IActionResult> Index([FromQuery] ImageQuery query, CancellationToken cancellationToken) =>
        View(new ImagesViewModel(await queries.GetImagesAsync(query, cancellationToken), query, await queries.GetCategoryOptionsAsync(cancellationToken),
            await queries.GetImageSummaryAsync(query, cancellationToken)));

    // Opened from a participant's page, the image page also steps through that participant's images (Previous and Next).
    public async Task<IActionResult> Details(int id, string? participant, CancellationToken cancellationToken)
    {
        var detail = await queries.GetImageAsync(id, cancellationToken);
        if (detail == null) return NotFound();
        if (!string.IsNullOrWhiteSpace(participant))
            ViewData[ParticipantStepsKey] = await queries.GetParticipantImageStepsAsync(participant, id, cancellationToken);
        return View(detail);
    }

    public const string ParticipantStepsKey = "ParticipantSteps";

    [HttpPost]
    public async Task<IActionResult> Release(int id, bool student, string holderId, string? returnUrl)
    {
        var result = await assignments.ReleaseAsync(id, student, holderId, AdminId);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return BackTo(returnUrl, nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> SetRemoved(int id, bool removed, string? participant)
    {
        var result = await assignments.SetRemovedAsync(id, removed, AdminId);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return RedirectToAction(nameof(Details), new { id, participant });
    }
}
