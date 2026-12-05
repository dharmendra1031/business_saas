using System.ComponentModel.DataAnnotations;
using BusinessSaas.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class PlatformOwnerBootstrap
{
    public static async Task<long> CreateAsync(IServiceProvider services, IConfiguration configuration,
        string? email, string? password)
    {
        if (long.TryParse(configuration["Platform:OwnerUserId"], out var existingOwnerId) &&
            existingOwnerId > 0)
            throw new InvalidOperationException("Platform owner is already configured.");

        var address = email?.Trim() ?? "";
        if (address.Length > 256 || !new EmailAddressAttribute().IsValid(address))
            throw new InvalidOperationException("A valid PLATFORM_BOOTSTRAP_EMAIL is required.");
        if (string.IsNullOrWhiteSpace(password) || password.Length < 16)
            throw new InvalidOperationException("PLATFORM_BOOTSTRAP_PASSWORD must have at least 16 characters.");

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync() ||
            db.Database.IsSqlServer() && (await db.Database.GetPendingMigrationsAsync()).Any())
            throw new InvalidOperationException("Apply migrations and verify database access before bootstrapping.");

        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByEmailAsync(address) is not null)
            throw new InvalidOperationException("This account already exists. Choose a dedicated admin email.");

        // Only a trusted operator may use this offline command after verifying the mailbox.
        var account = new AppUser { UserName = address, Email = address, EmailConfirmed = true };
        var result = await users.CreateAsync(account, password);
        if (!result.Succeeded)
            throw new InvalidOperationException("Account creation failed: " +
                string.Join(" ", result.Errors.Select(x => x.Description)));

        return account.Id;
    }

    // Offline, trusted host operator only. Never map this method to an HTTP route.
    public static async Task<long> RecoverAsync(IServiceProvider services, IConfiguration configuration,
        string? email, string? password, string? reason)
    {
        if (!long.TryParse(configuration["Platform:OwnerUserId"], out var id) || id <= 0)
            throw new InvalidOperationException("A configured platform owner is required.");
        var address = email?.Trim() ?? "";
        var incident = reason?.Trim() ?? "";
        if (address.Length > 254 || !new EmailAddressAttribute().IsValid(address) ||
            password is not { Length: >= 16 and <= 128 } || incident.Length is < 10 or > 180)
            throw new InvalidOperationException("Confirm the configured owner email, a 16–128 character new password and an incident reference.");

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync() ||
            db.Database.IsSqlServer() && (await db.Database.GetPendingMigrationsAsync()).Any())
            throw new InvalidOperationException("Apply reviewed migrations and verify database access before recovery.");

        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var account = await users.FindByIdAsync(id.ToString());
        if (account is null || !account.IsActive || !account.EmailConfirmed ||
            !string.Equals(account.Email, address, StringComparison.OrdinalIgnoreCase) ||
            await db.BusinessUsers.AnyAsync(x => x.UserId == id))
            throw new InvalidOperationException("Configured account is not an eligible dedicated platform owner.");
        if (await users.CheckPasswordAsync(account, password))
            throw new InvalidOperationException("Recovery requires a different password.");

        static void Check(IdentityResult result)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException("Platform recovery failed; no changes committed.");
        }

        Check(await AccountCredentials.Reset(users, account, password));
        Check(await users.SetTwoFactorEnabledAsync(account, false));
        Check(await users.ResetAuthenticatorKeyAsync(account));
        var cleared = (await users.GenerateNewTwoFactorRecoveryCodesAsync(account, 0))?.ToArray();
        if (cleared is null || cleared.Length != 0)
            throw new InvalidOperationException("Unable to revoke previous recovery codes.");
        Check(await users.UpdateSecurityStampAsync(account));
        db.PlatformAuditEvents.Add(new PlatformAuditEvent
        {
            // The schema requires an account FK; this is the affected account,
            // not a claim that the offline OS operator signed in as this user.
            ActorUserId = id, TargetType = "User", TargetId = id,
            Action = "PlatformOwner.OfflineRecovery",
            Reason = "Trusted host operator: " + incident,
            NewValue = "Password rotated; MFA enrollment required"
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return id;
    }
}
