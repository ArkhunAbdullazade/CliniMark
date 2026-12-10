using CliniMark.Core.Models;
using CliniMark.Core.Repositories;
using CliniMark.Infrastructure.Services;
using CliniMark.Presentation.Dtos;
using CliniMark.Presentation.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CliniMark.Presentation.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class MedDataController : Controller
{
    private readonly IMedDataRepository medDataRepository;
    private readonly UserManager<User> userManager;
    private readonly ILogger<MedDataController> logger;

    public MedDataController(IMedDataRepository medDataRepository, UserManager<User> userManager, ILogger<MedDataController> logger)
    {
        this.medDataRepository = medDataRepository;
        this.userManager = userManager;
        this.logger = logger;
    }

    [HttpPost]
    [Authorize(Roles = "Professional")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> ProcessAnnotatedMedData([FromBody] AnnotatedMedDataDto? dto)
    {
        if (!ModelState.IsValid || dto == null || dto.Id <= 0)
            return BadRequest(new { success = false, message = "Invalid annotation payload." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });

        try
        {
            // Image and researcher metadata always come from the database, never the browser.
            var result = await medDataRepository.SaveProfessionalAsync(user, new AnnotatedMedData
            {
                MedDataId = dto.Id,
                BoxCoordinates = dto.BoxCoordinates,
                ExtractedKeyword = dto.ExtractedKeyword,
                Timestamps = dto.Timestamps,
                PressedButton = dto.PressedButton,
                Comment = dto.Comment,
                TechnicalProblem = dto.TechnicalProblem,
                OutlineCopiedFrom = dto.CopiedFrom
            }, dto.AlsoFor);
            return SaveResult(result);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Annotation save failed for image {MedDataId} and user {UserId}.", dto.Id, user.Id);
            return StatusCode(503, new { success = false, message = "The annotation could not be saved. Keep this page open and retry." });
        }
    }

    // Changes a term the specialist already answered on this image (they selected it in the description), while the image
    // is still theirs. The replaced version is kept (AnswerRevisions). AlsoFor gives its outline to unanswered terms too.
    [HttpPost]
    [Authorize(Roles = "Professional")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> CorrectAnnotatedMedData([FromBody] AnnotatedMedDataDto? dto)
    {
        if (!ModelState.IsValid || dto == null || dto.Id <= 0)
            return BadRequest(new { success = false, message = "Invalid annotation payload." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });

        try
        {
            var result = await medDataRepository.CorrectProfessionalAsync(user, new AnnotatedMedData
            {
                MedDataId = dto.Id,
                BoxCoordinates = dto.BoxCoordinates,
                ExtractedKeyword = dto.ExtractedKeyword,
                PressedButton = dto.PressedButton,
                Comment = dto.Comment,
                OutlineCopiedFrom = dto.CopiedFrom
            }, dto.AlsoFor);
            return SaveResult(result);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Changing an answer failed for image {MedDataId} and user {UserId}.", dto.Id, user.Id);
            return StatusCode(503, new { success = false, message = "Your changes could not be saved. Keep this page open and retry." });
        }
    }

    [HttpPut]
    [Authorize(Roles = "Professional")]
    public async Task<IActionResult> NextImage([FromQuery] int medDataId)
    {
        if (medDataId <= 0) return BadRequest(new { success = false, message = "Invalid image id." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try { return SaveResult(await medDataRepository.CompleteProfessionalAsync(medDataId, user)); }
        catch (Exception exception)
        {
            logger.LogError(exception, "Completing image {MedDataId} failed for user {UserId}.", medDataId, user.Id);
            return StatusCode(503, new { success = false, message = "Completion could not be confirmed. Keep this page open and retry." });
        }
    }

    [HttpPut]
    [Authorize(Roles = "Professional")]
    public async Task<IActionResult> SkipImage([FromQuery] int medDataId)
    {
        if (medDataId <= 0) return BadRequest(new { success = false, message = "Invalid image id." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try { return SaveResult(await medDataRepository.SkipImageAsync(medDataId, user)); }
        catch (Exception exception)
        {
            logger.LogError(exception, "Skipping image {MedDataId} failed for user {UserId}.", medDataId, user.Id);
            return StatusCode(503, new { success = false, message = "The image could not be skipped. Keep this page open and retry." });
        }
    }

    [HttpGet]
    [Authorize(Roles = "Professional")]
    public async Task<IActionResult> CurrentAnnotations([FromQuery] int medDataId)
    {
        if (medDataId <= 0) return BadRequest(new { success = false, message = "Invalid image id." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false });
        var annotations = await medDataRepository.GetProfessionalAnnotationsAsync(medDataId, user);
        if (annotations == null) return StatusCode(403, new { success = false, message = "This image is not assigned to you." });
        var customs = await medDataRepository.GetCustomAnnotationsAsync(medDataId, user) ?? [];
        var checks = await medDataRepository.GetMetadataChecksAsync(medDataId, user) ?? [];
        var imageComment = await medDataRepository.GetImageCommentAsync(medDataId, user.Id);
        return Json(new
        {
            success = true,
            imageComment = imageComment?.Text ?? "",
            annotations = annotations.Select(item => new { item.ExtractedKeyword, item.PressedButton, item.BoxCoordinates, item.Comment, item.TechnicalProblem, item.OutlineCopiedFrom }),
            customAnnotations = customs.Select(item => new { item.Id, item.Term, item.Coordinates }),
            metadataChecks = checks.Select(item => new { item.Field, item.Verdict, item.CorrectedValue, item.IsNewValue })
        });
    }

    [HttpPost]
    [Authorize(Roles = "Professional")]
    [RequestSizeLimit(64_000)]
    public async Task<IActionResult> SaveMetadataChecks([FromBody] MetadataCheckListDto? dto)
    {
        if (!ModelState.IsValid || dto == null || dto.Id <= 0)
            return BadRequest(new { success = false, message = "Invalid label check." });
        if (!MetadataCheckOptions.TryRead(dto.Checks, out var answers, out var problem))
            return BadRequest(new { success = false, message = problem });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try { return SaveResult(await medDataRepository.SaveMetadataChecksAsync(user, dto.Id, answers)); }
        catch (Exception exception)
        {
            logger.LogError(exception, "Label check save failed for image {MedDataId} and user {UserId}.", dto.Id, user.Id);
            return StatusCode(503, new { success = false, message = "The answer could not be saved. Keep this page open and retry." });
        }
    }

    // The specialist's comment on the image, saved with the Comments panel's Save button (ImageComment); empty text removes it.
    [HttpPost]
    [Authorize(Roles = "Professional")]
    [RequestSizeLimit(64_000)]
    public async Task<IActionResult> SaveImageComment([FromBody] ImageCommentDto? dto)
    {
        if (!ModelState.IsValid || dto == null || dto.Id <= 0)
            return BadRequest(new { success = false, message = "Keep the comment below 4,000 characters." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try { return SaveResult(await medDataRepository.SaveImageCommentAsync(user, dto.Id, dto.Comment)); }
        catch (Exception exception)
        {
            logger.LogError(exception, "Image comment save failed for image {MedDataId} and user {UserId}.", dto.Id, user.Id);
            return StatusCode(503, new { success = false, message = "The comment could not be saved. Keep this page open and retry." });
        }
    }

    [HttpPost]
    [Authorize(Roles = "Professional")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> SaveCustomAnnotation([FromBody] CustomAnnotationDto? dto)
    {
        if (!ModelState.IsValid || dto == null || dto.Id <= 0)
            return BadRequest(new { success = false, message = "Name the annotation and draw a closed contour before saving." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try
        {
            var (result, id) = await medDataRepository.SaveCustomAnnotationAsync(user, dto.Id, dto.Term, dto.Coordinates);
            return result.Success ? Json(new { success = true, id }) : SaveResult(result);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Custom annotation save failed for image {MedDataId} and user {UserId}.", dto.Id, user.Id);
            return StatusCode(503, new { success = false, message = "The custom annotation could not be saved. Keep this page open and retry." });
        }
    }

    [HttpPost]
    [Authorize(Roles = "Professional")]
    public async Task<IActionResult> DeleteCustomAnnotation([FromQuery] int customAnnotationId)
    {
        if (customAnnotationId <= 0) return BadRequest(new { success = false, message = "Invalid custom annotation." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try { return SaveResult(await medDataRepository.DeleteCustomAnnotationAsync(user, customAnnotationId)); }
        catch (Exception exception)
        {
            logger.LogError(exception, "Custom annotation {CustomAnnotationId} could not be deleted for user {UserId}.", customAnnotationId, user.Id);
            return StatusCode(503, new { success = false, message = "The custom annotation could not be deleted. Keep this page open and retry." });
        }
    }

    // The tutorial was watched to the end, so it no longer opens by itself. Only the first time is recorded.
    [HttpPost]
    [Authorize(Roles = "Professional,Medical_Student")]
    public async Task<IActionResult> TutorialWatched()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        if (user.TutorialWatchedAt != null) return Json(new { success = true });
        user.TutorialWatchedAt = DateTime.UtcNow;
        return (await userManager.UpdateAsync(user)).Succeeded
            ? Json(new { success = true })
            : StatusCode(503, new { success = false, message = "This could not be saved, so the tutorial may open again next time." });
    }

    [HttpGet]
    [Authorize(Roles = "Professional,Medical_Student")]
    public async Task<IActionResult> AssignmentStatus([FromQuery] int medDataId)
    {
        if (medDataId <= 0) return BadRequest(new { success = false, message = "Invalid image id." });
        // Claims only, so the open page's background check costs one indexed query and no user lookup.
        var userId = userManager.GetUserId(User);
        if (userId == null) return Unauthorized(new { success = false });
        var assigned = await medDataRepository.RefreshAssignmentAsync(medDataId, userId, User.IsInRole("Medical_Student"));
        return Json(new { success = true, assigned });
    }

    // The open page's running total of active time on its image (imageTimer.js), shown to the study team in the admin
    // panel. Each report repeats the whole total, so a repeated or lost one changes nothing. Claims only, like the
    // assignment check, so these frequent small requests cost no user lookup.
    [HttpPost]
    [Authorize(Roles = "Professional,Medical_Student")]
    [RequestSizeLimit(4_000)]
    public async Task<IActionResult> RecordTime([FromBody] ImageTimeDto? dto, [FromServices] ImageTimeLog times)
    {
        if (!ModelState.IsValid || dto == null || dto.View == Guid.Empty)
            return BadRequest(new { success = false, message = "Invalid time report." });
        var userId = userManager.GetUserId(User);
        if (userId == null) return Unauthorized(new { success = false });
        try
        {
            var recorded = await times.RecordAsync(userId, User.IsInRole("Medical_Student"), dto.Id, dto.View, dto.Seconds, DateTime.UtcNow);
            return Json(new { success = true, recorded });
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Time on image {MedDataId} could not be recorded for user {UserId}.", dto.Id, userId);
            return StatusCode(503, new { success = false });
        }
    }

    [HttpPost]
    [Authorize(Roles = "Medical_Student")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> SubmitStudentAnnotations([FromBody] StudentAnnotationList? annotationList)
    {
        if (!ModelState.IsValid || annotationList?.Annotations == null)
            return BadRequest(new { success = false, message = "Invalid annotation payload." });
        var annotations = annotationList.Annotations.ToList();
        if (annotations.Count == 0 || annotations.Any(item => item == null || item.Id <= 0))
            return BadRequest(new { success = false, message = "Add at least one valid annotation." });
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized(new { success = false, message = "Your session has ended. Sign in again." });
        try
        {
            var result = await medDataRepository.SaveStudentAsync(user, annotations.Select(dto => new AnnotatedByStudentsMedData
            {
                MedDataId = dto.Id, Coordinates = dto.Coordinates, TextualAnnotation = dto.TextualAnnotation
            }).ToList());
            return result.Success ? Json(new { success = true, redirectUrl = "/Home/Student" }) : SaveResult(result);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Student annotation save failed for user {UserId}.", user.Id);
            return StatusCode(503, new { success = false, message = "The annotations could not be saved. Keep this page open and retry." });
        }
    }

    // Problem reports never depend on the image, the tools or the assignment, so they arrive even when those are broken.
    [HttpPost]
    [Authorize(Roles = "Professional,Medical_Student")]
    [EnableRateLimiting(ProblemReportRateLimit.PolicyName)]
    [RequestSizeLimit(64_000)]
    public async Task<IActionResult> ReportProblem([FromBody] ProblemReportDto? dto)
    {
        if (!ModelState.IsValid || dto == null || !ProblemReport.Kinds.Contains(dto.Kind)
            || (dto.Kind == ProblemReport.UserReport && string.IsNullOrWhiteSpace(dto.Message)))
            return BadRequest(new { success = false, message = "Describe the problem before sending it." });
        try
        {
            await medDataRepository.AddProblemReportAsync(new ProblemReport
            {
                CreatedAt = DateTime.UtcNow, UserId = userManager.GetUserId(User), MedDataId = dto.MedDataId > 0 ? dto.MedDataId : null,
                Kind = dto.Kind!, Term = dto.Term?.Trim(), Message = dto.Message?.Trim() ?? string.Empty, Details = dto.Details
            });
            return Json(new { success = true });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Problem report could not be stored for image {MedDataId}.", dto.MedDataId);
            return StatusCode(503, new { success = false, message = "The report could not be sent. Keep this page open and try again." });
        }
    }

    private IActionResult SaveResult(AnnotationSaveResult result) => result.Success
        ? Json(new { success = true })
        : StatusCode(result.Conflict ? 409 : 400, new { success = false, message = result.Message });
}
