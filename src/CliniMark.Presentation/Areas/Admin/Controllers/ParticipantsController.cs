using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Core.Services;
using CliniMark.Infrastructure.Services;
using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using CliniMark.Presentation.Dtos;
using CliniMark.Presentation.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

public class ParticipantsController(AdminQueryService queries, AssignmentAdminService assignments, ParticipantAdminService participants,
    IMedDataRepository images, UserManager<User> users, AnnotatorProgressService progress) : AdminController
{
    /// <summary>
    /// A specialist's annotation page exactly as they see it, read-only (requested 2027-01-02): the image they hold now,
    /// or else the one they would be given next, with their saved answers, header progress and Progress window. Nothing
    /// is written: no lock is taken or refreshed, no time is recorded and every save is blocked (previewMode.js; the
    /// annotation endpoints also refuse admins). No password is needed or seen.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Preview(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user == null) return NotFound();
        if (!await users.IsInRoleAsync(user, "Professional"))
        {
            Flash("The annotation page preview is for specialists.", success: false);
            return RedirectToAction(nameof(Details), new { id });
        }
        var (image, held) = await images.PeekProfessionalImageAsync(user);
        var (done, total) = await progress.CountsAsync(user);
        ViewBag.Counter = $"{done}/{total}";
        ViewBag.TutorialRequired = false;
        if (image == null) ViewBag.CompletedByMe = await images.CountCompletedByAsync(user, isStudent: false);
        ViewBag.MedDataKeywords = image != null ? (await images.GetKeywordsByMedDataIdAsync(image.Id)).ToList() : null;
        ViewBag.MetadataOptions = image != null ? MetadataCheckOptions.ForPage(await images.GetAddedMetadataValuesAsync()) : null;
        ViewBag.Preview = new AnnotationPreview(user.Id, string.IsNullOrWhiteSpace(user.FullName) ? "this participant" : user.FullName.Trim(), held,
            Url.Action(nameof(Details), new { id })!, Url.Action(nameof(PreviewAnnotations), new { id })!, Url.Action(nameof(PreviewProgress), new { id })!);
        return View("~/Views/Home/Professional.cshtml", image);
    }

    /// <summary>The preview's copy of the annotation page's one read (MedData/CurrentAnnotations), for the participant.</summary>
    [HttpGet]
    public async Task<IActionResult> PreviewAnnotations(string id, int medDataId)
    {
        var user = await users.FindByIdAsync(id);
        if (user == null || medDataId <= 0) return NotFound(new { success = false });
        // An image they don't hold (the one they would get next) has nothing of theirs on it yet.
        var annotations = await images.GetProfessionalAnnotationsAsync(medDataId, user) ?? [];
        var customs = await images.GetCustomAnnotationsAsync(medDataId, user) ?? [];
        var checks = await images.GetMetadataChecksAsync(medDataId, user) ?? [];
        var imageComment = await images.GetImageCommentAsync(medDataId, user.Id);
        return Json(new
        {
            success = true,
            imageComment = imageComment?.Text ?? "",
            annotations = annotations.Select(item => new { item.ExtractedKeyword, item.PressedButton, item.BoxCoordinates, item.Comment, item.TechnicalProblem, item.OutlineCopiedFrom }),
            customAnnotations = customs.Select(item => new { item.Id, item.Term, item.Coordinates }),
            metadataChecks = checks.Select(item => new { item.Field, item.Verdict, item.CorrectedValue, item.IsNewValue })
        });
    }

    /// <summary>The preview's Progress window: the participant's own, as Home/Progress gives it to them.</summary>
    [HttpGet]
    public async Task<IActionResult> PreviewProgress(string id, CancellationToken cancellationToken)
    {
        var model = await progress.GetAsync(id, cancellationToken);
        return model == null ? NotFound() : PartialView("~/Views/Home/_Progress.cshtml", model);
    }

    public async Task<IActionResult> Index(string? role, string? search, string? access, CancellationToken cancellationToken)
    {
        // Specialists only; students are listed on the Students page.
        var rows = (await queries.GetParticipantsAsync(cancellationToken)).Where(row => !row.Person.IsStudent).ToList();
        var filtered = rows
            .Where(row => access switch
            {
                "waiting" => row.Person.IsPending,
                "approved" => row.Person.HasAccess,
                "rejected" => row.Person.AccessStatus == ParticipantAccess.Rejected,
                _ => true
            })
            .Where(row => string.IsNullOrWhiteSpace(search) || new[] { row.Person.FullName, row.Person.Email, row.Person.University, row.Person.Code }
                .Any(value => value?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true))
            // Registrations waiting for a decision come first, oldest first, so none is overlooked.
            .OrderByDescending(row => row.Person.IsPending).ThenBy(row => row.Person.IsPending ? row.Person.CreatedAt : null)
            .ToList();
        return View(new ParticipantsViewModel(filtered, rows.Count, role, search, access));
    }

    // The breakdown's categories come from the page's own filters; none chosen means the participant's own selection.
    // The Images worked on list has its own filters (WorkQuery, w… keys), kept apart from the breakdown's.
    public async Task<IActionResult> Details(string id, [FromQuery] string[]? modality, [FromQuery] string[]? speciality,
        [FromQuery] string[]? bodyRegion, [FromQuery] WorkQuery work, CancellationToken cancellationToken)
    {
        var detail = await queries.GetParticipantAsync(id, cancellationToken);
        if (detail == null) return NotFound();
        ViewData["EmailsOn"] = participants.EmailsOn;
        if (detail.Row.Person.AccessDecidedBy is { } adminId)
            ViewData["DecidedBy"] = (await users.FindByIdAsync(adminId))?.Email ?? "a removed admin account";
        var person = detail.Row.Person;
        var people = await queries.GetPeopleAsync(cancellationToken);
        return View(new ParticipantPageModel(detail,
            await queries.GetParticipantBreakdownAsync(detail, modality, speciality, bodyRegion, cancellationToken),
            await queries.GetPrioritiesAsync(person, cancellationToken),
            await queries.GetCategoryOptionsAsync(cancellationToken),
            people.Where(other => other.Id != person.Id && other.Role == person.Role).OrderBy(other => other.DisplayName).ToList(),
            work, work.Apply(detail.Work)));
    }

    /// <summary>Adds a step (any values per category, and optionally a count of images) to the end of the participant's image order.</summary>
    [HttpPost]
    public async Task<IActionResult> AddPriority(string id, [FromForm] string[]? modality, [FromForm] string[]? speciality, [FromForm] string[]? bodyRegion,
        string? count, string? returnUrl, CancellationToken cancellationToken)
    {
        if (!TryCount(count, out var images))
        {
            Flash("The count must be a whole number, or blank for no count.", false);
            return BackToOrder(id, returnUrl);
        }
        var result = await participants.AddPriorityAsync(id, modality, speciality, bodyRegion, images, AdminId, cancellationToken, AdminUi.Label);
        Flash(result.Message, result.Released);
        return BackToOrder(id, returnUrl);
    }

    /// <summary>Moves a step of the image order up or down, removes it, or ("count") sets how many images it asks for.</summary>
    [HttpPost]
    public async Task<IActionResult> ChangePriority(string id, int step, string? change, string? count, string? returnUrl, CancellationToken cancellationToken)
    {
        if (change == "count" && !TryCount(count, out _))
        {
            Flash("The count must be a whole number, or blank for no count.", false);
            return BackToOrder(id, returnUrl);
        }
        TryCount(count, out var images);
        var result = await participants.ChangePriorityAsync(id, step, change ?? "", AdminId, cancellationToken, AdminUi.Label, images);
        Flash(result.Message, result.Released);
        return BackToOrder(id, returnUrl);
    }

    // Blank means no count; anything else must be a whole number (the service checks the range).
    private static bool TryCount(string? text, out int? count)
    {
        count = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var digits = text.Trim().Replace(",", "").Replace(" ", "");
        if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)) return false;
        count = value;
        return true;
    }

    private IActionResult BackToOrder(string id, string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl + "#image-order")
            : Redirect(Url.Action(nameof(Details), new { id }) + "#image-order");

    /// <summary>Removes the participant from the study, first moving their saved work to the chosen participant, if any.</summary>
    [HttpPost]
    public async Task<IActionResult> Remove(string id, string? moveTo, CancellationToken cancellationToken)
    {
        var result = await participants.RemoveAsync(id, moveTo, AdminId, cancellationToken);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return result.Released ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// The study team's decision on a registration: approve with the images chosen in the form, reject, or change the
    /// images of someone already approved.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Access(string id, string? decision, ImageFiltersDto filters, bool email, CancellationToken cancellationToken)
    {
        AccessDecision? choice = decision switch
        {
            "approve" => AccessDecision.Approve,
            "reject" => AccessDecision.Reject,
            "images" => AccessDecision.ChangeImages,
            _ => null
        };
        if (choice == null) return BadRequest();
        if (choice != AccessDecision.Reject && !ModelState.IsValid)
        {
            Flash(string.Join(" ", ModelState.Values.SelectMany(value => value.Errors).Select(error => error.ErrorMessage).Distinct()), false);
            return RedirectToAction(nameof(Details), new { id });
        }
        var result = await participants.DecideAccessAsync(id, choice.Value, ImageFiltersDto.JoinSelection(filters.Speciality),
            ImageFiltersDto.JoinSelection(filters.BodyRegion), ImageFiltersDto.JoinSelection(filters.ImageModality), email, AdminId, cancellationToken);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Live count for the access form: the images a selection would offer this participant now, per modality.</summary>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Availability(string id, ImageFiltersDto filters, CancellationToken cancellationToken)
    {
        var person = (await queries.GetPeopleAsync(cancellationToken)).FirstOrDefault(item => item.Id == id);
        if (person == null) return NotFound();
        if (!ModelState.IsValid) return Json(new { available = 0, byModality = Array.Empty<object>() });
        var selection = ImageSelectionFilters.Parse(ImageFiltersDto.JoinSelection(filters.Speciality),
            ImageFiltersDto.JoinSelection(filters.BodyRegion), ImageFiltersDto.JoinSelection(filters.ImageModality));
        var byModality = await images.CountAvailableByModalityAsync(selection, person.IsStudent, person.Id);
        return Json(new
        {
            available = byModality.Sum(item => item.Available),
            byModality = byModality.Select(item => new { modality = item.Modality, available = item.Available })
        });
    }

    // The time a participant spent on each image; their total is the sum of the rows.
    public async Task<IActionResult> Time(string id, string? sort, CancellationToken cancellationToken)
    {
        var data = await queries.GetParticipantTimeAsync(id, cancellationToken);
        return data == null ? NotFound() : View(new ParticipantTimeViewModel(data, sort == "time"));
    }

    [HttpPost]
    public async Task<IActionResult> ReleaseLocks(string id)
    {
        var released = await assignments.ReleaseAllForUserAsync(id, AdminId);
        queries.InvalidateOverview();
        Flash(released == 0 ? "This participant holds no locks." : $"Released {released} lock(s). Saved answers were kept.", released > 0);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> CorrectEmail(string id, string? email)
    {
        var result = await participants.CorrectEmailAsync(id, email, AdminId);
        queries.InvalidateOverview();
        Flash(result.Message, result.Released);
        return RedirectToAction(nameof(Details), new { id });
    }
}
