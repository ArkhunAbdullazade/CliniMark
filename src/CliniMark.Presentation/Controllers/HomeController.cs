using System.Diagnostics;
using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Infrastructure.Services;
using CliniMark.Presentation.Dtos;
using CliniMark.Presentation.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CliniMark.Presentation.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class HomeController : Controller
{
    private readonly IMedDataRepository medDataRepository;
    private readonly UserManager<User> userManager;
    private readonly ILogger<HomeController> logger;
    private readonly AnnotatorProgressService progress;

    public HomeController(
        IMedDataRepository medDataRepository,
        UserManager<User> userManager,
        ILogger<HomeController> logger,
        AnnotatorProgressService progress)
    {
        this.medDataRepository = medDataRepository;
        this.userManager = userManager;
        this.logger = logger;
        this.progress = progress;
    }

    [AllowAnonymous]
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            if (User.IsInRole(IdentityService.AdminRole))
            {
                return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
            }

            if (User.IsInRole("Medical_Student"))
            {
                return RedirectToAction(nameof(Student));
            }

            if (User.IsInRole("Professional"))
            {
                return RedirectToAction(nameof(Professional));
            }

            logger.LogWarning("User is authenticated but has no role.");
            return View("Error", new ErrorViewModel
            {
                RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier,
                ErrorMessage = "Authentication error: no valid role assigned to your account"
            });
        }

        return RedirectToAction("Login", "Identity");
    }

    [Authorize(Roles = "Professional")]
    public async Task<IActionResult> Professional()
    {
        try
        {
            var user = await userManager.GetUserAsync(User);
            if (user == null)
            {
                logger.LogWarning("User is null in Professional action despite authenticated request.");
                return RedirectToAction("Login", "Identity");
            }

            if (!ImageSelectionFilters.Parse(user.Speciality, user.BodyRegion, user.ImageModality).HasSelection)
                return RedirectToAction("Filters", "Identity");

            var (medData, _) = await medDataRepository.GetNthMedDataBySpecialityAndPositionAsync(
                user.Speciality,
                "professional",
                user.BodyRegion,
                user.ImageModality,
                user.Id);

            // The header's Progress button: images they completed out of those plus the ones still open to them.
            var (done, total) = await progress.CountsAsync(user);
            ViewBag.Counter = $"{done}/{total}";
            ViewBag.TutorialRequired = user.TutorialWatchedAt == null;
            // With nothing left, the end-of-series screen thanks them for what they completed in these filters.
            if (medData == null) ViewBag.CompletedByMe = await medDataRepository.CountCompletedByAsync(user, isStudent: false);
            ViewBag.MedDataKeywords = medData != null
                ? (await medDataRepository.GetKeywordsByMedDataIdAsync(medData.Id)).ToList()
                : null;
            ViewBag.MetadataOptions = medData != null
                ? MetadataCheckOptions.ForPage(await medDataRepository.GetAddedMetadataValuesAsync())
                : null;

            return View(medData);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error in Professional action.");
            return RedirectToAction(nameof(Error));
        }
    }

    [Authorize(Roles = "Medical_Student")]
    public async Task<IActionResult> Student()
    {
        try
        {
            var user = await userManager.GetUserAsync(User);
            if (user == null)
            {
                logger.LogWarning("User is null in Student action despite authenticated request.");
                return RedirectToAction("Login", "Identity");
            }

            if (!ImageSelectionFilters.Parse(user.Speciality, user.BodyRegion, user.ImageModality).HasSelection)
                return RedirectToAction("Filters", "Identity");

            var (medData, counter) = await medDataRepository.GetNthMedDataBySpecialityAndPositionAsync(
                user.Speciality,
                "medical student",
                user.BodyRegion,
                user.ImageModality,
                user.Id);

            ViewBag.Counter = counter;
            ViewBag.TutorialRequired = user.TutorialWatchedAt == null;
            if (medData == null) ViewBag.CompletedByMe = await medDataRepository.CountCompletedByAsync(user, isStudent: true);

            return View(medData);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error in Student action.");
            return RedirectToAction(nameof(Error));
        }
    }

    /// <summary>
    /// The Progress window on the annotation page (progressPanel.js loads it each time it opens): the specialist's own
    /// work and the whole study's progress as the Overview shows it, never anything about another named participant.
    /// </summary>
    [Authorize(Roles = "Professional")]
    [HttpGet]
    public async Task<IActionResult> Progress(CancellationToken cancellationToken)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();
        var model = await progress.GetAsync(user.Id, cancellationToken);
        return model == null ? NotFound() : PartialView("_Progress", model);
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
