using CliniMark.Core.Services;
using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

public class ImagesController(AdminQueryService queries, AssignmentAdminService assignments) : AdminController
{
    public async Task<IActionResult> Index([FromQuery] ImageQuery query, CancellationToken cancellationToken) =>
        View(new ImagesViewModel(await queries.GetImagesAsync(query, cancellationToken), query, await queries.GetCategoryOptionsAsync(cancellationToken),
            await queries.GetImageSummaryAsync(query, cancellationToken)));

    // Opened from a list, the image page steps through that list with Previous and Next: a participant's Images worked on
    // (participant=, with that list's w… filters), or the Images page with its filters (list=images, as Medical terms links).
    public async Task<IActionResult> Details(int id, string? participant, string? list, [FromQuery] WorkQuery work, [FromQuery] ImageQuery query,
        CancellationToken cancellationToken)
    {
        var detail = await queries.GetImageAsync(id, cancellationToken);
        if (detail == null) return NotFound();
        var carried = Request.QueryString.Value ?? "";
        if (!string.IsNullOrWhiteSpace(participant))
        {
            var steps = await queries.GetParticipantImageStepsAsync(participant, id, work, cancellationToken);
            if (steps != null)
            {
                var back = Url.Action("Details", "Participants", new { id = participant }) + new QueryBuilder(work.Pairs()).ToQueryString() + "#worked-on";
                ViewData[StepsKey] = new ImageStepsModel("Images worked on by", steps.Person.DisplayName, back, steps.Filtered, steps.Position, steps.Count,
                    steps.PreviousId, steps.NextId, carried, back, "Back to their list");
            }
        }
        else if (list == ListImages)
        {
            var steps = await queries.GetImageListStepsAsync(query, id, cancellationToken);
            var filters = Request.Query.Where(pair => pair.Key is not ("list" or "page"))
                .SelectMany(pair => pair.Value.Where(value => !string.IsNullOrEmpty(value)).Select(value => new KeyValuePair<string, string>(pair.Key, value!)))
                .Append(new KeyValuePair<string, string>("page", steps.PageOfImage.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            var back = Url.Action("Index") + new QueryBuilder(filters).ToQueryString();
            ViewData[StepsKey] = new ImageStepsModel(query.ActiveFilters > 0 ? "Images matching your filters" : "All images", null, null,
                query.ActiveFilters > 0, steps.Position, steps.Count, steps.PreviousId, steps.NextId, carried, back, "Back to the list");
        }
        return View(detail);
    }

    public const string StepsKey = "ImageSteps", ListImages = "images";

    [HttpPost]
    public async Task<IActionResult> Release(int id, bool student, string holderId, string? returnUrl)
    {
        var result = await assignments.ReleaseAsync(id, student, holderId, AdminId);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return BackTo(returnUrl, nameof(Details), new { id });
    }

    // Back to the same image page, with the list it was opened from.
    [HttpPost]
    public async Task<IActionResult> SetRemoved(int id, bool removed, string? returnUrl)
    {
        var result = await assignments.SetRemovedAsync(id, removed, AdminId);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return BackTo(returnUrl, nameof(Details), new { id });
    }
}
