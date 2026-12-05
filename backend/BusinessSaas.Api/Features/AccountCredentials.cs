using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

internal static class AccountCredentials
{
    internal sealed record ResetRequest(string? Password, string? Reason);

    internal static bool ValidReset(ResetRequest request) =>
        request.Password is { Length: >= 12 and <= 128 } &&
        request.Reason?.Trim().Length is >= 10 and <= 200;

    internal static IResult InvalidReset() =>
        Results.BadRequest(new { message = "Use a 12–128 character password and an audit reason (10–200 characters)." });

    internal static IResult Failed(IdentityResult result) =>
        Results.BadRequest(new { message = string.Join(" ", result.Errors.Select(x => x.Description)) });

    internal static async Task<IdentityResult> Reset(UserManager<AppUser> users, AppUser account, string password)
    {
        // Identity generates and consumes the reset token internally; nothing is mailed or exposed.
        var token = await users.GeneratePasswordResetTokenAsync(account);
        account.AccessFailedCount = 0;
        account.LockoutEnd = null;
        return await users.ResetPasswordAsync(account, token, password);
    }

    // The customer directory and credential checks share the existing owner-account policy.
    internal static IQueryable<AppUser> OwnerAccounts(AppDbContext db) =>
        db.Users.Where(x =>
            !db.BusinessUsers.Any(m => m.UserId == x.Id && m.RoleCode != "Owner") &&
            (db.BusinessUsers.Any(m => m.UserId == x.Id && m.RoleCode == "Owner") ||
             db.PlatformAuditEvents.Any(e => e.TargetId == x.Id && e.TargetType == "User" && e.Action == "OwnerAccount.CreatedByAdmin")));

    internal static Task<bool> IsOwnerAccount(AppDbContext db, long id) =>
        OwnerAccounts(db).AnyAsync(x => x.Id == id);

    internal static void Audit(AppDbContext db, ClaimsPrincipal actor, long id, string action, string reason) =>
        db.PlatformAuditEvents.Add(new PlatformAuditEvent {
            ActorUserId = long.Parse(actor.FindFirstValue(ClaimTypes.NameIdentifier)!),
            Action = action, TargetType = "User", TargetId = id, Reason = reason.Trim()
        });
}
