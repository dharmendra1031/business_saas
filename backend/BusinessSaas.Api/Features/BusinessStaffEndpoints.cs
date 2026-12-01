using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class BusinessStaffEndpoints
{
    public static void MapBusinessStaffEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/staff")
            .RequireAuthorization();

        group.MapGet("", async (long businessId, ClaimsPrincipal user, AppDbContext db) =>
        {
            if (!await IsOwner(user, db, businessId))
                return Results.NotFound();

            var staff = await (from member in db.BusinessUsers.AsNoTracking()
                               join account in db.Users.AsNoTracking()
                                   on member.UserId equals account.Id
                               where member.BusinessId == businessId
                               orderby member.RoleCode, account.Email
                               select new { membershipId = member.Id, userId = account.Id, account.Email, member.RoleCode, account.IsActive })
                .ToListAsync();

            var grants = await (from grant in db.BusinessUserLocations.AsNoTracking()
                                join member in db.BusinessUsers.AsNoTracking() on grant.BusinessUserId equals member.Id
                                join location in db.BusinessLocations.AsNoTracking() on grant.LocationId equals location.Id
                                where member.BusinessId == businessId && location.BusinessId == businessId
                                select grant).ToListAsync();
            return Results.Ok(staff.Select(member => new { member.userId, member.Email, member.RoleCode, member.IsActive,
                locationIds = grants.Where(g => g.BusinessUserId == member.membershipId).Select(g => g.LocationId).OrderBy(id => id) }));
        });

        group.MapPost("", async (long businessId, AddStaffRequest request,
            ClaimsPrincipal user, AppDbContext db, UserManager<AppUser> users,
            IConfiguration configuration, IWebHostEnvironment environment) =>
        {
            if (!await IsOwner(user, db, businessId))
                return Results.NotFound();
            if (!await CanEditSubscription(db, businessId))
                return Results.Problem("Subscription is not active. Editing is unavailable.",
                    statusCode: StatusCodes.Status403Forbidden);


            var role = request.RoleCode?.Trim() ?? "";
            var email = request.Email?.Trim() ?? "";
            if (role is not ("Manager" or "Cashier"))
                return Results.BadRequest(new { message = "Choose Manager or Cashier." });
            if (string.IsNullOrWhiteSpace(email) || email.Length > 256 ||
                !new EmailAddressAttribute().IsValid(email))
                return Results.BadRequest(new { message = "Enter a valid account email." });

            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (!await IsOwner(user, db, businessId)) return Results.NotFound();
            if (!await CanEditSubscription(db, businessId)) return Results.StatusCode(403);
            var locationIds = request.LocationIds ?? await db.BusinessLocations.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.IsPrimary).Select(x => x.Id).ToArrayAsync();
            if (locationIds.Length == 0 || !await ValidLocations(db, businessId, locationIds))
                return Results.BadRequest(new { message = "Select at least one valid branch in this business." });

            var account = await users.FindByEmailAsync(email);
            if (request.Password is not null)
            {
                if (request.Password.Length is < 12 or > 128)
                    return Results.BadRequest(new { message = "Use a password of 12–128 characters." });
                if (account is not null)
                    return Results.Conflict(new { message = "Login ID already exists. Use a different login ID." });
                if (await ActiveUserLimitReached(db, businessId)) return UserLimitConflict();
                account = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
                var created = await users.CreateAsync(account, request.Password);
                if (!created.Succeeded) return AccountCredentials.Failed(created);
                AccountCredentials.Audit(db, user, account.Id, "StaffAccount.Created", $"Business {businessId}; role {role}");
            }
            else
            {
                // Legacy fixture-only attachment; released production/staging hosts create fresh staff credentials.
                if (!environment.IsDevelopment() && !environment.IsEnvironment("RetailAcceptance"))
                    return Results.BadRequest(new { message = "A password is required to create a staff account." });
                if (account is null)
                    return Results.BadRequest(new { message = "Account does not exist." });
                if (PlatformOwner.IsOwnerId(account.Id, configuration))
                    return Results.BadRequest(new { message = "Platform owner cannot join a customer business." });
                if (await db.BusinessUsers.AnyAsync(x => x.BusinessId == businessId && x.UserId == account.Id))
                    return Results.Conflict(new { message = "This user already has business access." });
                if (account.IsActive && await ActiveUserLimitReached(db, businessId)) return UserLimitConflict();
            }
            var member = new BusinessUser { BusinessId = businessId, UserId = account.Id, RoleCode = role };
            db.BusinessUsers.Add(member);
            try
            {
                await db.SaveChangesAsync();
                db.BusinessUserLocations.AddRange(locationIds.Select(id => new BusinessUserLocation
                    { BusinessUserId = member.Id, LocationId = id }));
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (DbUpdateException error) when (
                error.InnerException is SqlException { Number: 2601 or 2627 })
            {
                return Results.Conflict(new { message = "This user already has business access." });
            }

            return Results.Ok(new { userId = account.Id, email = account.Email, roleCode = role, locationIds, account.IsActive });
        });

        group.MapPost("/{userId:long}/reset-password", async (long businessId, long userId,
            AccountCredentials.ResetRequest request, ClaimsPrincipal actor, AppDbContext db,
            UserManager<AppUser> users, IConfiguration configuration) =>
        {
            if (!AccountCredentials.ValidReset(request)) return AccountCredentials.InvalidReset();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (!await IsOwner(actor, db, businessId)) return Results.NotFound();
            if (!await CanEditSubscription(db, businessId)) return Results.StatusCode(403);
            if (!await CanManageAccount(db, configuration, businessId, userId)) return Results.NotFound();
            var account = await users.FindByIdAsync(userId.ToString());
            if (account is null) return Results.NotFound();
            var result = await AccountCredentials.Reset(users, account, request.Password!);
            if (!result.Succeeded) return AccountCredentials.Failed(result);
            AccountCredentials.Audit(db, actor, userId, "StaffAccount.PasswordReset", request.Reason!);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });

        group.MapPut("/{userId:long}/status", async (long businessId, long userId,
            AccountStatusRequest request, ClaimsPrincipal actor, AppDbContext db,
            UserManager<AppUser> users, IConfiguration configuration) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (!await IsOwner(actor, db, businessId)) return Results.NotFound();
            if (!await CanEditSubscription(db, businessId)) return Results.StatusCode(403);
            if (!await CanManageAccount(db, configuration, businessId, userId)) return Results.NotFound();
            var account = await users.FindByIdAsync(userId.ToString());
            if (account is null) return Results.NotFound();
            if (request.IsActive is null || request.ExpectedIsActive is null)
                return Results.BadRequest(new { message = "Select an account status." });
            if (account.IsActive == request.IsActive.Value) return Results.NoContent();
            if (account.IsActive != request.ExpectedIsActive.Value)
                return Results.Conflict(new { message = "Account status changed. Reload before saving." });
            if (request.IsActive.Value && await ActiveUserLimitReached(db, businessId))
                return UserLimitConflict();
            account.IsActive = request.IsActive.Value;
            var result = await users.UpdateSecurityStampAsync(account);
            if (!result.Succeeded) return AccountCredentials.Failed(result);
            AccountCredentials.Audit(db, actor, userId, account.IsActive ? "StaffAccount.Activated" : "StaffAccount.Deactivated",
                $"Business {businessId}; owner changed account access");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.NoContent();
        });

        group.MapPut("/{userId:long}/locations", async (long businessId, long userId, LocationRequest request,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (!await IsOwner(user, db, businessId)) return Results.NotFound();
            if (!await CanEditSubscription(db, businessId)) return Results.StatusCode(403);
            var member = await db.BusinessUsers.SingleOrDefaultAsync(x => x.BusinessId == businessId &&
                x.UserId == userId && (x.RoleCode == "Manager" || x.RoleCode == "Cashier"));
            if (member is null) return Results.NotFound();
            if (request.LocationIds is null || request.ExpectedLocationIds is null ||
                !await ValidLocations(db, businessId, request.LocationIds))
                return Results.BadRequest(new { message = "Select valid branches in this business." });
            var existing = await db.BusinessUserLocations.Where(x => x.BusinessUserId == member.Id).ToListAsync();
            var current = existing.Select(x => x.LocationId).OrderBy(x => x).ToArray();
            var requested = request.LocationIds.OrderBy(x => x).ToArray();
            if (current.SequenceEqual(requested))
                return Results.Ok(new { userId, locationIds = requested });
            if (!current.SequenceEqual(request.ExpectedLocationIds.OrderBy(x => x)))
                return Results.Conflict(new { message = "Branch access changed. Reload before saving." });
            db.BusinessUserLocations.RemoveRange(existing.Where(x => !requested.Contains(x.LocationId)));
            db.BusinessUserLocations.AddRange(requested.Where(id => !current.Contains(id))
                .Select(id => new BusinessUserLocation { BusinessUserId = member.Id, LocationId = id }));
            try
            {
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return Results.Ok(new { userId, locationIds = requested });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error) ||
                error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
            { return Results.Conflict(new { message = "Branch access changed. Reload before saving." }); }
        });

        group.MapDelete("{userId:long}", async (long businessId, long userId,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            if (!await IsOwner(user, db, businessId))
                return Results.NotFound();
            if (!await CanEditSubscription(db, businessId))
                return Results.Problem("Subscription is not active. Editing is unavailable.",
                    statusCode: StatusCodes.Status403Forbidden);


            var staff = await db.BusinessUsers.SingleOrDefaultAsync(x =>
                x.BusinessId == businessId && x.UserId == userId && x.RoleCode != "Owner");
            if (staff is null)
                return Results.NotFound();

            db.BusinessUsers.Remove(staff);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    // Called only inside the existing serializable staff creation/activation
    // transactions. Count active business members, including the owner, against
    // the paid version already assigned to this business (never the latest draft).
    // Trial and legacy unconfigured quotas retain their existing behaviour.
    private static Task<bool> ActiveUserLimitReached(AppDbContext db, long businessId) =>
        (from subscription in db.BusinessSubscriptions.AsNoTracking()
         join plan in db.PublishedPlanVersions.AsNoTracking()
             on subscription.PaidPlanVersionId equals (long?)plan.Id
         where subscription.BusinessId == businessId && subscription.Status == "Active" &&
             plan.MaxUsers.HasValue &&
             (from member in db.BusinessUsers
              join account in db.Users on member.UserId equals account.Id
              where member.BusinessId == businessId && account.IsActive
              select member.Id).Count() >= plan.MaxUsers.Value
         select subscription.Id).AnyAsync();

    private static IResult UserLimitConflict() => Results.Conflict(new {
        code = "PLAN_USER_LIMIT_REACHED",
        message = "The active user limit of this business's paid plan has been reached."
    });

    private static Task<bool> CanEditSubscription(AppDbContext db, long businessId) =>
        db.BusinessSubscriptions.AsNoTracking().AnyAsync(x =>
            x.BusinessId == businessId &&
            (x.Status == "Active" && x.PaidStartsAtUtc <= DateTime.UtcNow &&
                x.PaidEndsAtUtc > DateTime.UtcNow && x.PaidPlanVersionId != null ||
                x.Status == "Trial" && x.TrialEndsAtUtc > DateTime.UtcNow));

    private static Task<bool> IsOwner(ClaimsPrincipal user, AppDbContext db, long businessId)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Task.FromResult(false);

        return db.BusinessUsers.AsNoTracking().AnyAsync(x =>
            x.BusinessId == businessId && x.UserId == userId && x.RoleCode == "Owner");
    }

    private static async Task<bool> ValidLocations(AppDbContext db, long businessId, long[] ids) =>
        ids.Length <= 100 && ids.All(id => id > 0) && ids.Distinct().Count() == ids.Length &&
        await db.BusinessLocations.CountAsync(x => x.BusinessId == businessId && ids.Contains(x.Id)) == ids.Length;

    // Global credentials cannot be modified by one owner when a legacy account
    // belongs to another business or has ever been used as a business owner.
    private static async Task<bool> CanManageAccount(AppDbContext db, IConfiguration config, long businessId, long userId) =>
        !PlatformOwner.IsOwnerId(userId, config) &&
        await db.BusinessUsers.AnyAsync(x => x.BusinessId == businessId && x.UserId == userId &&
            (x.RoleCode == "Manager" || x.RoleCode == "Cashier")) &&
        !await db.BusinessUsers.AnyAsync(x => x.UserId == userId &&
            (x.BusinessId != businessId || x.RoleCode == "Owner")) &&
        !await db.Businesses.AnyAsync(x => x.CreatedByUserId == userId);

    private sealed record AddStaffRequest(string? Email, string? RoleCode, long[]? LocationIds = null, string? Password = null);
    private sealed record AccountStatusRequest(bool? IsActive, bool? ExpectedIsActive);
    private sealed record LocationRequest(long[]? LocationIds, long[]? ExpectedLocationIds);
}
