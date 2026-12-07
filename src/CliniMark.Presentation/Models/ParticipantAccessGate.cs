using System.Security.Claims;
using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Presentation.Models;

/// <summary>
/// Keeps a participant out of the study until the study team approves them (ParticipantAccess). Until then they can
/// sign in, but every page leads to the waiting page and every other request is refused, including images and saves.
/// The status is read on each request, so an approval takes effect on their next click. Admins are never held here.
/// </summary>
public static class ParticipantAccessGate
{
    public const string WaitingPath = "/Identity/Awaiting";
    public const string RefusedMessage = "Your registration is waiting for the study team's approval.";

    // The only addresses a participant without access may use: the waiting page, signing out, and the error page.
    private static readonly string[] Open = ["/identity/awaiting", "/identity/endsession", "/identity/logout", "/identity/accessdenied", "/home/error"];

    public static bool IsOpen(string? path)
    {
        var value = (path ?? "").TrimEnd('/').ToLowerInvariant();
        return Open.Contains(value);
    }

    public static async Task InvokeAsync(HttpContext context, Func<Task> next)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true || user.IsInRole(IdentityService.AdminRole)
            || !(user.IsInRole("Professional") || user.IsInRole("Medical_Student")) || IsOpen(context.Request.Path.Value))
        {
            await next();
            return;
        }
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var status = id == null ? null : await context.RequestServices.GetRequiredService<MedDataDbContext>().Users.AsNoTracking()
            .Where(account => account.Id == id).Select(account => account.AccessStatus).SingleOrDefaultAsync(context.RequestAborted);
        if (ParticipantAccess.IsApproved(status))
        {
            await next();
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
        {
            var wantsPage = context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
            if (wantsPage)
            {
                context.Response.Redirect(WaitingPath);
                return;
            }
        }
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { success = false, error = RefusedMessage }, context.RequestAborted);
    }
}
