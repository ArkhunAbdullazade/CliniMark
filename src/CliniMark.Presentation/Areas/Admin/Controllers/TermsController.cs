using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

/// <summary>The distinct medical terms of the study's images: how many specialists already annotated and how many are left.</summary>
public class TermsController(AdminQueryService queries) : AdminController
{
    public async Task<IActionResult> Index([FromQuery] TermQuery query, CancellationToken cancellationToken)
    {
        var (rows, summary) = await queries.GetTermsAsync(query, cancellationToken);
        return View(new TermsViewModel(rows, summary, query, await queries.GetCategoryOptionsAsync(cancellationToken)));
    }
}
