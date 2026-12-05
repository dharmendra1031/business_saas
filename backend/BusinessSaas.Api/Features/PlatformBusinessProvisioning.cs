using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class PlatformBusinessProvisioning
{
    private const string TrialPlanCode = "STARTER";
    private static readonly string[] RequiredModules = ["CATALOG", "PURCHASE", "INVENTORY"];

    public static void MapPlatformBusinessProvisioning(this WebApplication app)
    {
        var group = app.MapGroup("/api/platform").RequireAuthorization();

        group.MapGet("/provisioning-eligibility", async (ClaimsPrincipal actor,
            IConfiguration config, AppDbContext db, IWebHostEnvironment environment) =>
        {
            if (!PlatformOwner.IsOwner(actor, config)) return Results.Forbid();

            var types = await BusinessEndpoints.ProvisionableTypes(db, RetailModule.FoodSnacksProvisioningEnabled(environment, config))
                .Select(x => new { x.Id, x.Code, x.Name }).ToListAsync();
            var trialDays = GetTrialDays(config);
            var block = trialDays is null ? TrialUnavailable :
                types.Count == 0 ? TypeUnavailable : await GetPlatformBlock(db, environment, config);
            if (block is not null) types.Clear();
            var typeIds = types.Select(x => x.Id).ToArray();
            var foodTypeIds = types.Where(x => x.Code == RetailModule.FoodTypeCode).Select(x => x.Id).ToArray();
            var subtypes = await db.BusinessSubtypes.AsNoTracking()
                .Where(x => x.IsActive && typeIds.Contains(x.BusinessTypeId) &&
                    (!foodTypeIds.Contains(x.BusinessTypeId) || x.Id == RetailModule.FoodSnacksSubtypeId))
                .OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new { x.Id, x.BusinessTypeId, x.Code, x.Name }).ToListAsync();
            return Results.Ok(new { types, subtypes, block, trialDays });
        });

        group.MapGet("/owner-lookup", async (string? email, ClaimsPrincipal actor,
            IConfiguration config, UserManager<AppUser> users, AppDbContext db) =>
        {
            if (!PlatformOwner.IsOwner(actor, config)) return Results.Forbid();
            var requestedEmail = email?.Trim() ?? "";
            if (requestedEmail.Length is < 5 or > 254)
                return Results.BadRequest(new { message = "Enter a valid owner email address." });

            var owner = await users.FindByEmailAsync(requestedEmail);
            if (owner is null) return Results.NotFound();
            if (PlatformOwner.IsOwnerId(owner.Id, config) ||
                !owner.IsActive || await db.BusinessUsers.AnyAsync(x => x.UserId == owner.Id && x.RoleCode != "Owner"))
                return Results.Conflict(new
                {
                    code = "OWNER_ACCOUNT_UNAVAILABLE",
                    message = "This existing account cannot be assigned as Owner. Do not create duplicate credentials."
                });
            if (!owner.EmailConfirmed)
                return Results.Conflict(new
                {
                    message = "This account is not approved. Confirm ownership before assigning a business."
                });

            return Results.Ok(new { owner.Id, owner.Email, verified = true });
        });

        // Manual account approval by the MFA-verified platform owner, not mailbox verification.
        group.MapPost("/owner-accounts", async (CreateOwnerAccountRequest request,
            ClaimsPrincipal actor, IConfiguration config, UserManager<AppUser> users, AppDbContext db) =>
        {
            if (!PlatformOwner.IsOwner(actor, config)) return Results.Forbid();
            var email = request.Email?.Trim() ?? "";
            var reason = request.Reason?.Trim() ?? "";
            if (email.Length is < 5 or > 254 || !new EmailAddressAttribute().IsValid(email) ||
                reason.Length is < 10 or > 200 || !request.Confirmed ||
                request.Password is not { Length: >= 12 and <= 128 })
                return Results.BadRequest(new { message = "Enter a valid login email, a 12–128 character password, an audit reason and confirm the account." });

            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            if (await users.FindByEmailAsync(email) is not null)
                return Results.Conflict(new { message = "Account already exists. Use Owner lookup; credentials will not be changed." });
            var owner = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
            var result = await users.CreateAsync(owner, request.Password);
            if (!result.Succeeded)
                return Results.BadRequest(new { message = string.Join(" ", result.Errors.Select(x => x.Description)) });
            db.PlatformAuditEvents.Add(new PlatformAuditEvent {
                ActorUserId = long.Parse(actor.FindFirstValue(ClaimTypes.NameIdentifier)!),
                Action = "OwnerAccount.CreatedByAdmin", TargetType = "User", TargetId = owner.Id,
                Reason = reason, NewValue = "Account approved manually; no email verification performed"
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Created("/api/platform/owner-lookup?email=" + Uri.EscapeDataString(email),
                new { owner.Id, owner.Email, verified = true });
        });

        group.MapPost("/owner-accounts/{userId:long}/reset-password", async (long userId, AccountCredentials.ResetRequest request,
            ClaimsPrincipal actor, IConfiguration config, UserManager<AppUser> users, AppDbContext db) =>
        {
            if (!PlatformOwner.IsOwner(actor, config)) return Results.Forbid();
            if (!AccountCredentials.ValidReset(request)) return AccountCredentials.InvalidReset();
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            if (PlatformOwner.IsOwnerId(userId, config) || !await AccountCredentials.IsOwnerAccount(db, userId))
                return Results.NotFound();
            var account = await users.FindByIdAsync(userId.ToString());
            if (account is null) return Results.NotFound();
            var result = await AccountCredentials.Reset(users, account, request.Password!);
            if (!result.Succeeded) return AccountCredentials.Failed(result);
            AccountCredentials.Audit(db, actor, userId, "OwnerAccount.PasswordReset", request.Reason!);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });

        group.MapPost("/businesses", async (ProvisionBusinessRequest request,
            ClaimsPrincipal actor, IConfiguration config, AppDbContext db,
            UserManager<AppUser> users, IWebHostEnvironment environment) =>
        {
            if (!PlatformOwner.IsOwner(actor, config)) return Results.Forbid();

            var name = request.Name?.Trim() ?? "";
            var email = request.OwnerEmail?.Trim() ?? "";
            var country = request.CountryCode?.Trim().ToUpperInvariant() ?? "";
            var currency = request.CurrencyCode?.Trim().ToUpperInvariant() ?? "";
            var zone = request.TimeZoneId?.Trim() ?? "";
            var location = request.LocationName?.Trim() ?? "";
            var key = request.RequestKey?.Trim() ?? "";
            var plan = request.PlanCode?.Trim().ToUpperInvariant() ?? "";

            if (name.Length is < 2 or > 150 || email.Length is < 5 or > 254 ||
                location.Length is < 2 or > 100 || key.Length is < 12 or > 80 ||
                plan != TrialPlanCode || request.BusinessSubtypeId is <= 0)
                return Results.BadRequest(new
                {
                    message = "Provide a business name, verified owner, first location and a valid Starter trial."
                });

            if (!BusinessEndpoints.ValidMarket(country, currency, zone))
                return Results.BadRequest(new { message = "Choose a supported country, currency and timezone." });

            var owner = await users.FindByEmailAsync(email);
            if (owner is null || PlatformOwner.IsOwnerId(owner.Id, config) || !owner.IsActive)
                return Results.BadRequest(new { message = "Choose an existing approved business owner account." });
            if (!owner.EmailConfirmed)
                return Results.Conflict(new { message = "The owner account must be approved before assignment." });

            // The current CreatedByUserId column is also used by existing owner
            // directories. Keep its legacy owner association; the actual platform
            // provisioning actor is recorded independently in PlatformAuditEvents.
            async Task<IResult> CheckExistingAsync()
            {
                var existing = await db.Businesses.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.CreatedByUserId == owner.Id && x.CreationKey == key);
                if (existing is null) return Results.NotFound();

                var firstLocation = await db.BusinessLocations.AsNoTracking()
                    .Where(x => x.BusinessId == existing.Id && x.IsPrimary)
                    .Select(x => x.Name).FirstOrDefaultAsync();
                var subscription = await db.BusinessSubscriptions.AsNoTracking()
                    .Where(x => x.BusinessId == existing.Id)
                    .Select(x => new { x.PlanCode, x.TrialEndsAtUtc }).SingleOrDefaultAsync();
                var matches = existing.Name == name && existing.BusinessTypeId == request.BusinessTypeId &&
                    existing.BusinessSubtypeId == request.BusinessSubtypeId &&
                    existing.CountryCode == country && existing.CurrencyCode == currency &&
                    existing.TimeZoneId == zone && firstLocation == location && subscription?.PlanCode == plan;
                return matches ? Results.Ok(new { existing.Id, alreadyExists = true, subscription!.TrialEndsAtUtc }) :
                    Results.Conflict(new { message = "This request key was already used for another setup. Reload before retrying." });
            }

            var before = await CheckExistingAsync();
            if (before is not Microsoft.AspNetCore.Http.HttpResults.NotFound) return before;

            var trialDays = GetTrialDays(config);
            if (trialDays is null)
                return Results.Json(TrialUnavailable, statusCode: StatusCodes.Status503ServiceUnavailable);
            if (request.ExpectedTrialDays is int expected && expected != trialDays.Value)
                return Results.Conflict(new ProvisioningBlock(
                    "TRIAL_DURATION_CHANGED", "The trial duration changed. Review and confirm the updated duration."));

            var actorId = long.Parse(actor.FindFirstValue(ClaimTypes.NameIdentifier)!);
            await using var transaction = await db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable);
            try
            {
                // Serialize provisioning for the same owner before taking membership
                // range locks. A concurrent retry must recover the committed business.
                var currentOwner = db.Database.IsSqlServer()
                    ? await db.Users.FromSqlInterpolated(
                        $"SELECT * FROM [AspNetUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {owner.Id}")
                        .AsNoTracking().SingleOrDefaultAsync()
                    : await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner.Id);
                if (currentOwner is null || !currentOwner.IsActive || !currentOwner.EmailConfirmed)
                    return Results.Conflict(new { message = "The owner account is no longer available for assignment." });
                var existing = await CheckExistingAsync();
                if (existing is not Microsoft.AspNetCore.Http.HttpResults.NotFound) return existing;

                // Recheck eligibility after entering the provisioning transaction:
                // a stale wizard selection cannot bypass a freshly paused business type.
                var typeCode = await BusinessEndpoints.ProvisionableTypes(db, RetailModule.FoodSnacksProvisioningEnabled(environment, config))
                    .Where(x => x.Id == request.BusinessTypeId)
                    .Select(x => x.Code).SingleOrDefaultAsync();
                var block = typeCode is null ? TypeUnavailable : await GetPlatformBlock(db, environment, config);
                if (block is not null) return Results.Conflict(block);
                if (typeCode == RetailModule.FoodTypeCode && request.BusinessSubtypeId != RetailModule.FoodSnacksSubtypeId)
                    return Results.Conflict(new ProvisioningBlock("BUSINESS_SUBTYPE_NOT_AVAILABLE",
                        "Only Food & Snacks Shop is available under Food & Restaurant."));
                if (request.BusinessSubtypeId is long subtypeId && !await db.BusinessSubtypes.AnyAsync(x =>
                    x.Id == subtypeId && x.BusinessTypeId == request.BusinessTypeId && x.IsActive))
                    return Results.Conflict(new ProvisioningBlock("BUSINESS_SUBTYPE_NOT_AVAILABLE",
                        "The selected subtype is no longer available for this business type. Review the business details."));
                if (await db.BusinessUsers.AnyAsync(x => x.UserId == owner.Id && x.RoleCode != "Owner"))
                    return Results.Conflict(new { message = "A staff account cannot be assigned as a business owner." });

                var business = new Business
                {
                    Name = name,
                    BusinessTypeId = request.BusinessTypeId,
                    BusinessSubtypeId = request.BusinessSubtypeId,
                    CreatedByUserId = owner.Id,
                    CreationKey = key,
                    CountryCode = country,
                    CurrencyCode = currency,
                    TimeZoneId = zone
                };
                db.Businesses.Add(business);
                await db.SaveChangesAsync();

                db.BusinessUsers.Add(new BusinessUser
                {
                    BusinessId = business.Id, UserId = owner.Id, RoleCode = "Owner"
                });
                db.BusinessLocations.Add(new BusinessLocation
                {
                    BusinessId = business.Id, Name = location, Code = "MAIN", IsPrimary = true
                });
                var trialEndsAtUtc = DateTime.UtcNow.AddDays(trialDays.Value);
                db.BusinessSubscriptions.Add(new BusinessSubscription
                {
                    BusinessId = business.Id, PlanCode = plan, Status = "Trial",
                    TrialEndsAtUtc = trialEndsAtUtc
                });
                if (typeCode == "RETAIL" || typeCode == RetailModule.FoodTypeCode)
                    RetailModule.AddBusinessDefaults(db, business.Id);
                db.PlatformAuditEvents.Add(new PlatformAuditEvent
                {
                    ActorUserId = actorId,
                    Action = "Business.Provisioned",
                    TargetType = "Business",
                    TargetId = business.Id,
                    Reason = "Platform provisioning: approved account assigned as Owner",
                    NewValue = $"OwnerUserId:{owner.Id}" + (business.BusinessSubtypeId is long assignedSubtype
                        ? $";BusinessSubtypeId:{assignedSubtype}" : "")
                });
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return Results.Created($"/api/platform/businesses/{business.Id}",
                    new { business.Id, alreadyExists = false, trialEndsAtUtc });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error) ||
                error is DbUpdateException { InnerException: DbException { ErrorCode: 19 } })
            {
                // SQL Server may already have rolled back a deadlock victim.
                // Release the transaction before querying the winner's committed result.
                await transaction.DisposeAsync();
                db.ChangeTracker.Clear();
                var existing = await CheckExistingAsync();
                return existing is Microsoft.AspNetCore.Http.HttpResults.NotFound
                    ? Results.Conflict(new { message = "Business setup is being changed. Retry the same request." })
                    : existing;
            }
        });
    }

    private static readonly ProvisioningBlock TypeUnavailable = new(
        "BUSINESS_TYPE_NOT_AVAILABLE", "New business provisioning is unavailable for this type.");
    private static readonly ProvisioningBlock TrialUnavailable = new(
        "TRIAL_CONFIGURATION_UNAVAILABLE", "Trial configuration is not available.");

    private static int? GetTrialDays(IConfiguration config) =>
        int.TryParse(config["Saas:TrialDays"], out var days) && days is >= 1 and <= 90 ? days : null;

    private static async Task<ProvisioningBlock?> GetPlatformBlock(
        AppDbContext db, IWebHostEnvironment environment, IConfiguration config)
    {
        if (await PlatformStatusEndpoints.ActiveMaintenance(db) is not null)
            return new("PLATFORM_MAINTENANCE",
                "New business creation is temporarily paused for maintenance.");

        var blockedModule = await PlatformModuleReleaseEndpoints.FirstUnavailable(
            db, environment, config, RequiredModules);
        if (blockedModule is not null)
            return new("MODULE_NOT_AVAILABLE",
                $"Required module {blockedModule} is not available for new businesses.");

        return null;
    }

    private sealed record ProvisioningBlock(string Code, string Message);

    private sealed record CreateOwnerAccountRequest(string? Email, string? Password, string? Reason, bool Confirmed);

    private sealed record ProvisionBusinessRequest(
        string? Name, long BusinessTypeId, string? CountryCode,
        string? CurrencyCode, string? TimeZoneId, string? OwnerEmail,
        string? LocationName, string? PlanCode, string? RequestKey, int? ExpectedTrialDays,
        long? BusinessSubtypeId = null);
}
