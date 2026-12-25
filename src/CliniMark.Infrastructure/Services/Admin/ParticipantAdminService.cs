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

    /// <summary>
    /// Removes a participant from the study. Their account is closed (they can no longer annotate, and signing in shows
    /// that the account was closed) and hidden from the admin panel, but kept, so nobody else's export code changes.
    /// With <paramref name="moveToUserId"/>, everything they saved moves to that participant of the same role first:
    /// answers, earlier versions, own findings, label checks, image comments, time spent, and the locks on images with
    /// saved work. If both have saved work on the same image nothing changes, because the two sets can't be merged.
    /// Without it, their saved work stays in the data under "Removed account". Their other locks are released.
    /// </summary>
    public async Task<ReleaseResult> RemoveAsync(string userId, string? moveToUserId, string adminUserId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await MedDataRepository.BeginWorkflowAsync(context, cancellationToken);
        var user = await userManager.FindByIdAsync(userId);
        if (user == null || user.AccessStatus == ParticipantAccess.Removed) return new ReleaseResult(false, "This participant was already removed.");
        var roles = await userManager.GetRolesAsync(user);
        if (roles.Contains(IdentityService.AdminRole) || !roles.Any(role => role is "Professional" or "Medical_Student"))
            return new ReleaseResult(false, "Only participant accounts can be removed here.");
        var isStudent = roles.Contains("Medical_Student");
        var name = string.IsNullOrWhiteSpace(user.FullName) ? "This participant" : user.FullName.Trim();
        var email = user.Email;

        User? target = null;
        if (!string.IsNullOrWhiteSpace(moveToUserId))
        {
            target = await userManager.FindByIdAsync(moveToUserId);
            if (target == null || target.Id == user.Id || target.AccessStatus == ParticipantAccess.Removed
                || !await userManager.IsInRoleAsync(target, isStudent ? "Medical_Student" : "Professional"))
                return new ReleaseResult(false, $"Choose another {(isStudent ? "student" : "specialist")} to receive the saved work. Nothing was changed.");
        }

        var moved = new Dictionary<string, int>();
        var locksMoved = 0;
        if (target != null)
        {
            var theirs = await ImagesWithWorkAsync(user.Id, email, isStudent, cancellationToken);
            var overlap = theirs.Intersect(await ImagesWithWorkAsync(target.Id, target.Email, isStudent, cancellationToken)).Order().ToList();
            if (overlap.Count > 0)
                return new ReleaseResult(false, $"{name} and {target.FullName?.Trim() ?? "that participant"} both saved work on image {string.Join(", ", overlap.Take(10).Select(id => "#" + id))}{(overlap.Count > 10 ? $" and {overlap.Count - 10} more" : "")}, which can't be merged, so nothing was changed.");

            moved["answers"] = isStudent
                ? await context.AnnotatedByStudentsMedDatas.Where(item => item.Email == email).ExecuteUpdateAsync(set => set
                    .SetProperty(item => item.Email, target.Email).SetProperty(item => item.FullName, target.FullName)
                    .SetProperty(item => item.University, target.University).SetProperty(item => item.Position, target.Position)
                    .SetProperty(item => item.ClinicalExperience, target.ClinicalExperience).SetProperty(item => item.OrcidId, target.OrcidId), cancellationToken)
                : await context.AnnotatedMedDatas.Where(item => item.Email == email).ExecuteUpdateAsync(set => set
                    .SetProperty(item => item.Email, target.Email).SetProperty(item => item.FullName, target.FullName)
                    .SetProperty(item => item.University, target.University).SetProperty(item => item.Position, target.Position)
                    .SetProperty(item => item.ClinicalExperience, target.ClinicalExperience).SetProperty(item => item.OrcidId, target.OrcidId), cancellationToken);
            moved["earlierVersions"] = await context.AnswerRevisions.Where(item => item.UserId == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.UserId, target.Id), cancellationToken);
            moved["ownFindings"] = await context.CustomAnnotations.Where(item => item.UserId == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.UserId, target.Id), cancellationToken);
            moved["labelChecks"] = await context.MetadataChecks.Where(item => item.UserId == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.UserId, target.Id), cancellationToken);
            moved["imageComments"] = await context.ImageComments.Where(item => item.UserId == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.UserId, target.Id), cancellationToken);
            moved["timeEntries"] = await context.ImageTimes.Where(item => item.UserId == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.UserId, target.Id), cancellationToken);
        }

        // An image with saved work stays reserved for whoever now owns that work; every other lock goes back to the pool.
        var locked = await context.MedDatas.Where(image => isStudent ? image.LockedByStudentUserId == user.Id : image.LockedByUserId == user.Id)
            .ToListAsync(cancellationToken);
        foreach (var image in locked)
        {
            if (isStudent) MedDataRepository.ClearStudentLock(image);
            else if (target != null && await context.AnnotatedMedDatas.AnyAsync(answer => answer.MedDataId == image.Id && answer.Email == target.Email, cancellationToken))
            {
                image.LockedByUserId = target.Id;
                locksMoved++;
            }
            else MedDataRepository.ClearProfessionalLock(image);
        }
        await context.ParticipantPriorities.Where(step => step.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);

        user.AccessStatus = ParticipantAccess.Removed;
        user.AccessDecidedAt = DateTime.UtcNow;
        user.AccessDecidedBy = adminUserId;
        var update = await userManager.UpdateAsync(user);
        if (!update.Succeeded) return new ReleaseResult(false, string.Join(" ", update.Errors.Select(error => error.Description)));
        // Signs them out on their next request (the access check already refuses everything but the closed-account page).
        await userManager.UpdateSecurityStampAsync(user);
        // Their name, so the log still says who was removed once the account is hidden; never an address.
        context.AdminActions.Add(AssignmentAdminService.Audit(adminUserId, "remove-participant", null, user.Id, new
        {
            name, movedTo = target?.Id, movedToName = target?.FullName, moved, locksMoved, locksReleased = locked.Count - locksMoved
        }));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var answers = moved.GetValueOrDefault("answers");
        return new ReleaseResult(true, target == null
            ? $"{name} was removed from the study and can no longer annotate."
            : $"{name} was removed from the study. {answers} saved {(isStudent ? "group" : "answer")}{(answers == 1 ? "" : "s")} moved to {target.FullName?.Trim() ?? "the chosen participant"}{(locksMoved > 0 ? $", with {locksMoved} unfinished image{(locksMoved == 1 ? "" : "s")} now reserved for them" : "")}.");
    }

    private async Task<HashSet<int>> ImagesWithWorkAsync(string userId, string? email, bool isStudent, CancellationToken cancellationToken)
    {
        var images = isStudent
            ? await context.AnnotatedByStudentsMedDatas.Where(item => item.Email == email).Select(item => item.MedDataId).ToListAsync(cancellationToken)
            : await context.AnnotatedMedDatas.Where(item => item.Email == email).Select(item => item.MedDataId).ToListAsync(cancellationToken);
        images.AddRange(await context.CustomAnnotations.Where(item => item.UserId == userId).Select(item => item.MedDataId).ToListAsync(cancellationToken));
        images.AddRange(await context.MetadataChecks.Where(item => item.UserId == userId).Select(item => item.MedDataId).ToListAsync(cancellationToken));
        images.AddRange(await context.ImageComments.Where(item => item.UserId == userId).Select(item => item.MedDataId).ToListAsync(cancellationToken));
        return images.ToHashSet();
    }

    // A count above this is surely a typing slip: no participant's selection holds that many images.
    public const int MaxStepCount = 100_000;

    /// <summary>
    /// Adds a step to the end of a participant's image order: any values per category (none matches any value) and,
    /// optionally, how many images they should complete in it before moving on.
    /// </summary>
    public async Task<ReleaseResult> AddPriorityAsync(string userId, IEnumerable<string?>? modality, IEnumerable<string?>? speciality,
        IEnumerable<string?>? bodyRegion, int? count, string adminUserId, CancellationToken cancellationToken = default, Func<string, string>? label = null)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null || user.AccessStatus == ParticipantAccess.Removed) return new ReleaseResult(false, "This participant no longer exists.");
        if (CountProblem(count) is { } problem) return new ReleaseResult(false, problem);
        var step = new ParticipantPriority
        {
            UserId = userId, Modality = ParticipantPriority.Join(modality), Speciality = ParticipantPriority.Join(speciality),
            BodyRegion = ParticipantPriority.Join(bodyRegion), Count = count, CreatedAt = DateTime.UtcNow
        };
        if (step.Modality == null && step.Speciality == null && step.BodyRegion == null)
            return new ReleaseResult(false, "Choose at least one modality, speciality or body region for this step.");
        var steps = await StepsAsync(userId, cancellationToken);
        // The same images twice only makes sense with counts ("100 brain MRIs, then 50 CTs, then 100 more brain MRIs").
        if (step.Count == null && steps.Any(item => item.Count == null && item.Modality == step.Modality && item.Speciality == step.Speciality
                && item.BodyRegion == step.BodyRegion))
            return new ReleaseResult(false, $"{Describe(step, label)} is already in their order.");
        step.Position = steps.Count + 1;
        context.ParticipantPriorities.Add(step);
        context.AdminActions.Add(AssignmentAdminService.Audit(adminUserId, "add-image-order-step", null, userId,
            new { step.Position, step.Modality, step.Speciality, step.BodyRegion, step.Count }));
        await context.SaveChangesAsync(cancellationToken);
        return new ReleaseResult(true, $"Added step {step.Position}: {Describe(step, label)}.");
    }

    // Shared with "Add as step" and changing a step's count; blank means no count.
    private static string? CountProblem(int? count) => count is { } value && (value < 1 || value > MaxStepCount)
        ? $"The count must be a whole number from 1 to {MaxStepCount:N0}, or blank for no count."
        : null;

    /// <summary>
    /// Moves a step one place up or down in a participant's image order, removes it, or ("count") sets how many images
    /// it asks for (blank for no count). Images already completed in the step keep counting.
    /// </summary>
    public async Task<ReleaseResult> ChangePriorityAsync(string userId, int stepId, string change, string adminUserId, CancellationToken cancellationToken = default,
        Func<string, string>? label = null, int? count = null)
    {
        var steps = await StepsAsync(userId, cancellationToken);
        var index = steps.FindIndex(item => item.Id == stepId);
        if (index < 0) return new ReleaseResult(false, "That step is no longer in their order.");
        var step = steps[index];
        var before = step.Count;
        switch (change)
        {
            case "up" when index > 0:
                (steps[index - 1], steps[index]) = (steps[index], steps[index - 1]);
                break;
            case "down" when index < steps.Count - 1:
                (steps[index + 1], steps[index]) = (steps[index], steps[index + 1]);
                break;
            case "remove":
                context.ParticipantPriorities.Remove(step);
                steps.RemoveAt(index);
                break;
            case "count" when CountProblem(count) is { } problem:
                return new ReleaseResult(false, problem);
            case "count" when count == step.Count:
                return new ReleaseResult(false, $"Step {step.Position} already asks for {CountText(count)}.");
            case "count":
                step.Count = count;
                break;
            case "up" or "down":
                return new ReleaseResult(false, "That step can't move further.");
            default:
                return new ReleaseResult(false, "Unknown change.");
        }
        for (var position = 0; position < steps.Count; position++) steps[position].Position = position + 1;
        context.AdminActions.Add(AssignmentAdminService.Audit(adminUserId, change switch
            {
                "remove" => "remove-image-order-step",
                "count" => "change-image-order-count",
                _ => "move-image-order-step"
            }, null, userId,
            new { change, step.Modality, step.Speciality, step.BodyRegion, step.Count, CountBefore = before }));
        await context.SaveChangesAsync(cancellationToken);
        return new ReleaseResult(true, change switch
        {
            "remove" => $"Removed {Describe(step, label)} from their order.",
            "count" => $"Step {step.Position} now asks for {CountText(step.Count)}: {Describe(step, label, withCount: false)}.",
            _ => $"Moved {Describe(step, label)} {change} to step {step.Position}."
        });
    }

    private static string CountText(int? count) => count switch
    {
        null => "no set number of images",
        1 => "1 image",
        { } value => $"{value:N0} images"
    };

    private Task<List<ParticipantPriority>> StepsAsync(string userId, CancellationToken cancellationToken) =>
        context.ParticipantPriorities.Where(step => step.UserId == userId).OrderBy(step => step.Position).ThenBy(step => step.Id).ToListAsync(cancellationToken);

    // The step in words for the admin's messages; label gives a value's display text (the admin pages pass the study's lists).
    public static string Describe(ParticipantPriority step, Func<string, string>? label = null, bool withCount = true)
    {
        label ??= Title;
        var what = string.Join(" · ", new[]
        {
            Names(step.Modalities, "Any modality", label),
            Names(step.Specialities, "any speciality", label),
            Names(step.BodyRegions, "any body region", label)
        });
        return withCount && step.Count is { } count ? $"{CountText(count)} of {what}" : what;
    }

    public static string Names(string[] values, string any, Func<string, string>? label = null) =>
        values.Length == 0 ? any : string.Join(", ", values.Select(label ?? Title));

    private static string Title(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
