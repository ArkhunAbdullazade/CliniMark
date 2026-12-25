using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

/// <summary>
/// Everything about medical students in one place: their progress, the students, their locks and their saved groups.
/// The other admin pages show specialists only.
/// </summary>
public class StudentsController(AdminQueryService queries, ResultsExportService export) : AdminController
{
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default)
    {
        var stats = await queries.GetOverviewAsync(cancellationToken: cancellationToken);
        var students = (await queries.GetParticipantsAsync(cancellationToken)).Where(row => row.Person.IsStudent).ToList();
        var locks = (await queries.GetLocksAsync(cancellationToken)).Where(row => row.Student).ToList();
        var groups = await queries.GetResponsesAsync(new ResponseQuery { Role = "student", Page = page }, cancellationToken);
        return View(new StudentsViewModel(stats, students, locks, groups, queries.StaleAfter));
    }

    // The image page's student side: the image with the students' groups and the student lock.
    public async Task<IActionResult> Image(int id, CancellationToken cancellationToken)
    {
        var detail = await queries.GetImageAsync(id, cancellationToken);
        if (detail == null) return NotFound();
        ViewData["StudentView"] = true;
        return View("~/Areas/Admin/Views/Images/Details.cshtml", detail);
    }

    public async Task<IActionResult> Download(IdentityMode identity, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await export.CreateResponsesCsvAsync(new ResponseQuery { Role = "student" }, identity, cancellationToken);
            return File(stream, "text/csv; charset=utf-8", $"clinimark-student-groups-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
        }
        catch (ExportBusyException exception)
        {
            Flash(exception.Message, false);
            return RedirectToAction(nameof(Index));
        }
    }
}
