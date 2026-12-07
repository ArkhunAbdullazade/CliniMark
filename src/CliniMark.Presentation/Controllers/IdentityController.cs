using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Core.Services;
using CliniMark.Infrastructure.Services;
using CliniMark.Presentation.Dtos;
using CliniMark.Presentation.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CliniMark.Presentation.Controllers;

public class IdentityController : Controller
{
    private readonly IMedDataRepository medDataRepository;
    private readonly IIdentityService identityService;
    private readonly UserManager<User> userManager;
    private readonly IConfiguration configuration;
    private readonly ILogger<IdentityController> logger;

    public IdentityController(
        IMedDataRepository medDataRepository,
        IIdentityService identityService,
        UserManager<User> userManager,
        IConfiguration configuration,
        ILogger<IdentityController> logger)
    {
        this.medDataRepository = medDataRepository;
        this.identityService = identityService;
        this.userManager = userManager;
        this.configuration = configuration;
        this.logger = logger;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToRoleBasedPage();
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            TempData["ReturnUrl"] = returnUrl;
        }

        ModelState.Clear();
        HandleTempDataErrors();

        return View();
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimit.PolicyName)]
    public async Task<IActionResult> PostLogin(LoginDto loginDto)
    {
        if (!ModelState.IsValid)
        {
            logger.LogWarning("Login form validation failed");
            return View("Login", loginDto);
        }

        var (succeeded, errors) = await identityService.LoginAsync(loginDto.Email, loginDto.Password);
        if (succeeded)
        {
            logger.LogInformation("Login succeeded.");

            if (TempData["ReturnUrl"] is string returnUrl && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }

            // Resolve the destination through the authenticated home request.
            return RedirectToAction("Index", "Home");
        }

        logger.LogWarning(
            "Login failed: {Errors}",
            errors != null && errors.Any() ? string.Join(", ", errors) : "No specific errors returned");

        foreach (var error in errors ?? ["Invalid email or password. Please try again."])
        {
            ModelState.AddModelError(string.Empty, error);
        }

        return View("Login", loginDto);
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout([FromBody] LogoutDto? logoutDto)
    {
        var userId = userManager.GetUserId(User);
        var isMedicalStudent = User.IsInRole("Medical_Student");
        try
        {
            if (logoutDto?.MedDataId is int medDataId && userId is not null)
            {
                logger.LogDebug(
                    "Releasing annotation lock for MedDataId {MedDataId}. AnnotationStarted: {AnnotationStarted}",
                    medDataId,
                    logoutDto.IsAnnotationStarted);

                await medDataRepository.UpdateLock(
                    medDataId,
                    logoutDto.KeywordStates ?? string.Empty,
                    logoutDto.IsAnnotationStarted,
                    isMedicalStudent,
                    userId);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error during logout");
        }
        await identityService.SignoutAsync();
        HttpContext.Session.Clear();
        return Json(new { success = true });
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Signup()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToRoleBasedPage();
        }

        if (!RegistrationEnabled) return SignupClosed();
        HandleTempDataErrors();
        // Drop any legacy form cache: older versions stored passwords in TempData.
        TempData.Remove("FormData");
        return View();
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SignInRateLimit.PolicyName)]
    public async Task<IActionResult> PostSignup([FromForm] SignupDto signupDto)
    {
        if (!RegistrationEnabled) return SignupClosed();
        try
        {

            if (!ModelState.IsValid)
            {
                return View("Signup", signupDto);
            }

            var newUser = new User
            {
                Email = signupDto.Email?.Trim(),
                FullName = signupDto.FullName?.Trim(),
                UserName = signupDto.Email?.Trim(),
                University = signupDto.University,
                Position = signupDto.Position,
                Speciality = ImageFiltersDto.JoinSelection(signupDto.Speciality),
                BodyRegion = ImageFiltersDto.JoinSelection(signupDto.BodyRegion),
                ImageModality = ImageFiltersDto.JoinSelection(signupDto.ImageModality),
                OrcidId = signupDto.OrcidId,
            };

            var roleName = signupDto.Position == "medical student" ? "Medical_Student" : "Professional";
            var (succeeded, signupErrors) = await identityService.SignupAsync(newUser, signupDto.Password, roleName);
            if (succeeded)
            {
                logger.LogInformation("User created successfully and assigned role: {Role}", roleName);
                TempData["Notice"] = SignupDoneNotice;
                return RedirectToAction(nameof(Login));
            }

            var errorList = signupErrors?.ToList() ?? [];
            if (errorList.Count == 0)
            {
                errorList.Add("This email is already in use.");
            }

            foreach (var error in errorList) ModelState.AddModelError(string.Empty, error);
            return View("Signup", signupDto);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception during signup process");
            ModelState.AddModelError(string.Empty, "Your account could not be created. Please try again or contact the researcher.");
            return View("Signup", signupDto);
        }
    }

    public const string SignupDoneNotice = "Thank you for registering. The study team will review your registration and email you as soon as you can start annotating.";
    public const string OutsideLimit = "Choose only from the images the study team selected for you.";

    // Where a participant waits until the study team approves them, or learns that their registration was not accepted.
    [HttpGet]
    [Authorize(Roles = "Professional,Medical_Student")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Awaiting()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (ParticipantAccess.IsApproved(user.AccessStatus)) return RedirectToRoleBasedPage();
        return View(user);
    }

    // Signing out from the waiting page, which has no annotation script.
    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EndSession()
    {
        await identityService.SignoutAsync();
        HttpContext.Session.Clear();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [Authorize(Roles = "Professional,Medical_Student")]
    public async Task<IActionResult> Filters([FromQuery] bool completed = false)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        // Arriving from the end-of-series screen: the page thanks them and invites a new series.
        ViewData["SeriesCompleted"] = completed;
        ViewData["AccessLimit"] = ImageAccessLimit.For(user);
        return View(new ImageFiltersDto
        {
            Speciality = SplitSelection(user.Speciality),
            BodyRegion = SplitSelection(user.BodyRegion),
            ImageModality = SplitSelection(user.ImageModality)
        });
    }

    [HttpPost]
    [Authorize(Roles = "Professional,Medical_Student")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Filters(ImageFiltersDto filters)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var limit = ImageAccessLimit.For(user);
        ViewData["AccessLimit"] = limit;
        if (!ModelState.IsValid) return View(filters);

        // Within the study team's limit only; an empty list takes the whole limit rather than meaning "all".
        var narrowed = limit.Narrow(ImageFiltersDto.JoinSelection(filters.Speciality), ImageFiltersDto.JoinSelection(filters.BodyRegion),
            ImageFiltersDto.JoinSelection(filters.ImageModality));
        if (narrowed is not var (speciality, bodyRegion, modality))
        {
            ModelState.AddModelError(string.Empty, OutsideLimit);
            return View(filters);
        }
        if (user.Speciality != speciality || user.BodyRegion != bodyRegion || user.ImageModality != modality)
        {
            await medDataRepository.ReleaseAssignmentsAsync(user.Id, User.IsInRole("Medical_Student"));
            user.Speciality = speciality;
            user.BodyRegion = bodyRegion;
            user.ImageModality = modality;
            var result = await userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, "Your image selections could not be saved. Please try again.");
                return View(filters);
            }
        }
        return RedirectToRoleBasedPage();
    }

    // Live count on the Filters page, so nobody picks a selection that leaves them with nothing to annotate.
    [HttpGet]
    [Authorize(Roles = "Professional,Medical_Student")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> FilterAvailability([FromQuery] ImageFiltersDto filters)
    {
        if (!ModelState.IsValid) return Json(new { available = 0 });
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Unauthorized();
        var narrowed = ImageAccessLimit.For(user).Narrow(ImageFiltersDto.JoinSelection(filters.Speciality),
            ImageFiltersDto.JoinSelection(filters.BodyRegion), ImageFiltersDto.JoinSelection(filters.ImageModality));
        if (narrowed is not var (speciality, bodyRegion, modality)) return Json(new { available = 0 });
        var selection = ImageSelectionFilters.Parse(speciality, bodyRegion, modality);
        return Json(new { available = await medDataRepository.CountAvailableAsync(selection, User.IsInRole("Medical_Student"), user.Id) });
    }

    // Registration:Enabled (default true). When false the study team creates every account (create-participants).
    public const string RegistrationSetting = "Registration:Enabled";
    public const string SignupClosedNotice = "Accounts are created by the study team. Sign in with the email address and password you received.";
    private bool RegistrationEnabled => configuration.GetValue(RegistrationSetting, true);

    private IActionResult SignupClosed()
    {
        TempData["Notice"] = SignupClosedNotice;
        return RedirectToAction(nameof(Login));
    }

    private static string[] SplitSelection(string? value) => (value ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        return View();
    }

    private IActionResult RedirectToRoleBasedPage()
    {
        if (User.IsInRole(IdentityService.AdminRole))
        {
            return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
        }

        if (User.IsInRole("Medical_Student"))
        {
            return RedirectToAction("Student", "Home");
        }

        if (User.IsInRole("Professional"))
        {
            return RedirectToAction("Professional", "Home");
        }

        logger.LogWarning("User {UserId} has no role assigned.", userManager.GetUserId(User));
        TempData["Errors"] = new List<string> { "Your account doesn't have any assigned roles. Please contact the administrator." };
        return RedirectToAction("AccessDenied", "Identity");
    }

    private void HandleTempDataErrors()
    {
        var errors = TempData["Errors"] switch
        {
            string error => [error],
            IEnumerable<string> errorList => errorList.ToArray(),
            _ => []
        };

        foreach (var error in errors)
        {
            ModelState.AddModelError(string.Empty, error);
        }

    }
}
