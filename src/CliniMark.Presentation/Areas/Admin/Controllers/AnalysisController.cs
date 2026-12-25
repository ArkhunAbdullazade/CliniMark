using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Areas.Admin.Models;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Areas.Admin.Controllers;

/// <summary>
/// Where the study is short of annotations: the combinations of modality, speciality and body region furthest from the
/// goal come first, so the team knows which clinicians to look for.
/// </summary>
public class AnalysisController(AdminQueryService queries) : AdminController
{
    public async Task<IActionResult> Index([FromQuery] AnalysisQuery query, CancellationToken cancellationToken) =>
        View(new AnalysisViewModel(await queries.GetAnalysisAsync(query, cancellationToken), await queries.GetCategoryOptionsAsync(cancellationToken)));
}
