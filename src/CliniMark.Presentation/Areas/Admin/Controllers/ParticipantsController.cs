using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Core.Services;
using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using CliniMark.Presentation.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

public class ParticipantsController(AdminQueryService queries, AssignmentAdminService assignments, ParticipantAdminService participants,
    IMedDataRepository images, UserManager<User> users) : AdminController
{
    public async Task<IActionResult> Index(string? role, string? search, string? access, CancellationToken cancellationToken)
    {
        var rows = await queries.GetParticipantsAsync(cancellationToken);
        var filtered = rows.Where(row => role switch
            {
                "specialist" => !row.Person.IsStudent,
                "student" => row.Person.IsStudent,
                _ => true
            })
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

    public async Task<IActionResult> Details(string id, CancellationToken cancellationToken)
    {
        var detail = await queries.GetParticipantAsync(id, cancellationToken);
        if (detail == null) return NotFound();
        ViewData["EmailsOn"] = participants.EmailsOn;
        if (detail.Row.Person.AccessDecidedBy is { } adminId)
            ViewData["DecidedBy"] = (await users.FindByIdAsync(adminId))?.Email ?? "a removed admin account";
        return View(detail);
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
