using CliniMark.Core.Models;
using static CliniMark.Infrastructure.Services.Notifications.NotificationHtml;

namespace CliniMark.Infrastructure.Services.Notifications;

/// <summary>
/// The emails a participant receives when the study team decides on their registration. Each is a Participant row in
/// the Notifications table, so it is sent within the email service's limits and tried again if sending fails.
/// </summary>
public static class AccessEmails
{
    public static Notification Approved(User user, string modalities, string specialities, string bodyRegions, NotificationOptions options, DateTime now)
    {
        var body = Paragraph($"Dear {Name(user)},")
            + Paragraph("Thank you for registering for CliniMark. The study team has approved your registration, and you can start annotating now.")
            + Heading("Your images")
            + Fields(Field.Text("Image modality", modalities), Field.Text("Speciality", specialities), Field.Text("Body region", bodyRegions))
            + Paragraph("Sign in with your email address and the password you chose when you registered.")
            + Button("Sign in to CliniMark", options.Link("/Identity/Login"))
            + Note("You can narrow this selection on the Filters page. To annotate other images, please ask the study team.");
        return Row(user, ParticipantAccess.Approved, "Your access is ready", body, now);
    }

    public static Notification Rejected(User user, DateTime now)
    {
        var body = Paragraph($"Dear {Name(user)},")
            + Paragraph("Thank you for registering for CliniMark and for your interest in the study.")
            + Paragraph("After reviewing your registration, the study team is unable to offer you access to the study at this time.");
        return Row(user, ParticipantAccess.Rejected, "Your registration", body, now);
    }

    private static string Name(User user) => string.IsNullOrWhiteSpace(user.FullName) ? "participant" : user.FullName.Trim();

    private static Notification Row(User user, string decision, string title, string body, DateTime now) => new()
    {
        Key = $"access:{user.Id}:{decision}:{now.Ticks}",
        Kind = Notification.Participant,
        Recipient = user.Email,
        Title = title,
        Body = body,
        CreatedAt = now
    };
}
