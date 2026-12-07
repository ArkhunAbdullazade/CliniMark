using CliniMark.Core.Models;
using CliniMark.Core.Services;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CliniMark.Infrastructure.Services.Admin;

public enum AccessDecision { Approve, Reject, ChangeImages }

public sealed class ParticipantAdminService
{
    private readonly MedDataDbContext context;
    private readonly UserManager<User> userManager;
    private readonly NotificationOptions? notifications;
    private readonly INotificationMailer? mailer;

    public ParticipantAdminService(MedDataDbContext context, UserManager<User> userManager,
        IOptions<NotificationOptions>? notifications = null, INotificationMailer? mailer = null)
    {
        this.context = context;
        this.userManager = userManager;
        this.notifications = notifications?.Value;
        this.mailer = mailer;
    }

    // Participant emails go out with the study team's notifications, so only where those are switched on.
    public bool EmailsOn => notifications is { Enabled: true } settings && settings.RecipientList.Count > 0 && mailer?.IsConfigured == true;

    /// <summary>
    /// The study team's decision on a participant. Approving (also after a rejection) opens the study to them with the
    /// images chosen here, which become both their filters and the limit they can only narrow. Changing images does the
    /// same for someone already approved. Rejecting is for a registration that is still waiting. Images they held under
    /// an earlier selection go back to the pool, as when a participant changes filters.
    /// </summary>
    public async Task<ReleaseResult> DecideAccessAsync(string userId, AccessDecision decision, string? speciality, string? bodyRegion,
        string? modality, bool emailThem, string adminUserId, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) return new ReleaseResult(false, "This participant no longer exists.");
        var roles = await userManager.GetRolesAsync(user);
        if (roles.Contains(IdentityService.AdminRole) || !roles.Any(role => role is "Professional" or "Medical_Student"))
            return new ReleaseResult(false, "Only participant accounts need approval.");
        var isStudent = roles.Contains("Medical_Student");
        var name = string.IsNullOrWhiteSpace(user.FullName) ? "This participant" : user.FullName.Trim();
        var before = (user.Speciality, user.BodyRegion, user.ImageModality);
        var now = DateTime.UtcNow;

        if (decision == AccessDecision.Reject)
        {
            if (user.AccessStatus != ParticipantAccess.Pending)
                return new ReleaseResult(false, "Only a registration that is still waiting can be rejected.");
            user.AccessStatus = ParticipantAccess.Rejected;
            user.AccessDecidedAt = now;
            user.AccessDecidedBy = adminUserId;
        }
        else
        {
            if (decision == AccessDecision.Approve && ParticipantAccess.IsApproved(user.AccessStatus))
                return new ReleaseResult(false, "This participant is already approved. Use Save image access to change their images.");
            if (decision == AccessDecision.ChangeImages && !ParticipantAccess.IsApproved(user.AccessStatus))
                return new ReleaseResult(false, "Approve this participant first.");
            var selection = ImageSelectionFilters.Parse(speciality, bodyRegion, modality);
            if (selection.Modalities.Length == 0 || selection.Specialities.Length == 0)
                return new ReleaseResult(false, "Choose at least one image modality and at least one speciality.");
            user.Speciality = user.AllowedSpeciality = string.Join(",", selection.Specialities);
            user.BodyRegion = user.AllowedBodyRegion = string.Join(",", selection.BodyRegions);
            user.ImageModality = user.AllowedModality = string.Join(",", selection.Modalities);
            if (decision == AccessDecision.Approve)
            {
                user.AccessStatus = ParticipantAccess.Approved;
                user.AccessDecidedAt = now;
                user.AccessDecidedBy = adminUserId;
            }
        }

        var update = await userManager.UpdateAsync(user);
        if (!update.Succeeded) return new ReleaseResult(false, string.Join(" ", update.Errors.Select(error => error.Description)));
        var changed = before != (user.Speciality, user.BodyRegion, user.ImageModality);
        if (decision == AccessDecision.Reject || changed)
            await new MedDataRepository(context).ReleaseAssignmentsAsync(user.Id, isStudent);

        var emailed = false;
        if (emailThem && decision != AccessDecision.ChangeImages && EmailsOn)
        {
            if (decision == AccessDecision.Approve)
            {
                var labels = await StudyLabels.LoadAsync(context, cancellationToken);
                context.Notifications.Add(AccessEmails.Approved(user, StudyLabels.Format(user.ImageModality, labels) ?? "",
                    StudyLabels.Format(user.Speciality, labels) ?? "", StudyLabels.Format(user.BodyRegion, labels) ?? "Any", notifications!, now));
            }
            else context.Notifications.Add(AccessEmails.Rejected(user, now));
            emailed = true;
        }
        var action = decision switch { AccessDecision.Approve => "approve-access", AccessDecision.Reject => "reject-access", _ => "change-image-access" };
        // Filter values and whether an email went out; never an address.
        context.AdminActions.Add(AssignmentAdminService.Audit(adminUserId, action, null, user.Id, new
        {
            speciality = user.AllowedSpeciality, bodyRegion = user.AllowedBodyRegion, modality = user.AllowedModality, emailed
        }));
        await context.SaveChangesAsync(cancellationToken);

        var email = emailed ? " An email telling them so goes out within a few minutes."
            : !emailThem || decision == AccessDecision.ChangeImages ? ""
            : " No email was sent, because email is switched off on this site. Please let them know yourself.";
        return decision switch
        {
            AccessDecision.Approve => new ReleaseResult(true, $"{name} is approved and can start annotating now, with the images chosen here.{email}"),
            AccessDecision.Reject => new ReleaseResult(true, $"{name}'s registration was rejected. They can't annotate; when they sign in, they see that it was not accepted.{email}"),
            _ => new ReleaseResult(true, changed ? $"Image access saved. {name} now gets only images within this selection." : "Image access saved. Nothing changed.")
        };
    }

    /// <summary>
    /// Corrects a mistyped email. Resuming work, completion and exports all match on the address copied onto each saved
    /// row, so the account and its rows change in one transaction, under the workflow lock so no save can slip between.
    /// Identity changes the security stamp too, which signs the person out within about 30 minutes.
    /// </summary>
    public async Task<ReleaseResult> CorrectEmailAsync(string userId, string? newEmail, string adminUserId, CancellationToken cancellationToken = default)
    {
        newEmail = newEmail?.Trim();
        if (!EmailFormat.IsValid(newEmail))
            return new ReleaseResult(false, "Enter a complete email address, such as name@example.org.");

        await using var transaction = await MedDataRepository.BeginWorkflowAsync(context, cancellationToken);
        var user = await userManager.FindByIdAsync(userId);
        if (user == null) return new ReleaseResult(false, "This participant no longer exists.");
        if (await userManager.IsInRoleAsync(user, IdentityService.AdminRole))
            return new ReleaseResult(false, "Admin accounts can't be changed here.");
        var oldEmail = user.Email;
        if (oldEmail == newEmail) return new ReleaseResult(false, "That is already this participant's email address.");
        var other = await userManager.FindByEmailAsync(newEmail!);
        if (other != null && other.Id != user.Id)
            return new ReleaseResult(false, "Another account already uses that address, so nothing was changed. That person can keep signing in with that account.");

        var result = await userManager.SetUserNameAsync(user, newEmail);
        if (result.Succeeded) result = await userManager.SetEmailAsync(user, newEmail);
        if (!result.Succeeded)
            return new ReleaseResult(false, string.Join(" ", result.Errors.Select(error => error.Description)));

        var answers = await context.AnnotatedMedDatas.Where(item => item.Email == oldEmail)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Email, newEmail), cancellationToken);
        var groups = await context.AnnotatedByStudentsMedDatas.Where(item => item.Email == oldEmail)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Email, newEmail), cancellationToken);
        // Counts only: the admin log never holds an address.
        context.AdminActions.Add(AssignmentAdminService.Audit(adminUserId, "correct-email", null, user.Id, new { answers, groups }));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ReleaseResult(true, $"Email corrected. {answers + groups} saved row(s) moved with it. They now sign in with the new address and their existing password.");
    }
}
