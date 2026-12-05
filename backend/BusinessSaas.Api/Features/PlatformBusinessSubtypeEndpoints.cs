using System.Data;
using System.Security.Claims;
using System.Text.Json;
using BusinessSaas.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

internal static class PlatformBusinessSubtypeEndpoints
{
    private sealed record SubtypeRequest(long BusinessTypeId, string? Code, string? Name,
        bool? IsActive, string? Reason, string? ExpectedName = null, bool? ExpectedIsActive = null);

    internal static void MapPlatformBusinessSubtypes(this WebApplication app)
    {
        var group = app.MapGroup("/api/platform/business-subtypes").RequireAuthorization();
        group.MapGet("", async (long businessTypeId, ClaimsPrincipal user,
            IConfiguration config, AppDbContext db, CancellationToken ct) =>
        {
            if (!PlatformOwner.IsOwner(user, config)) return Results.Forbid();
            if (!await db.BusinessTypes.AnyAsync(x => x.Id == businessTypeId, ct))
                return Results.NotFound();
            return Results.Ok(await db.BusinessSubtypes.AsNoTracking()
                .Where(x => x.BusinessTypeId == businessTypeId).OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new { x.Id, x.BusinessTypeId, x.Code, x.Name, x.IsActive }).ToListAsync(ct));
        });
        group.MapPost("", (SubtypeRequest request, ClaimsPrincipal user, IConfiguration config,
            AppDbContext db, CancellationToken ct) => PlatformOwner.IsOwner(user, config)
                ? Save(db, user, null, request, ct) : Task.FromResult<IResult>(Results.Forbid()));
        group.MapPut("/{id:long}", (long id, SubtypeRequest request, ClaimsPrincipal user,
            IConfiguration config, AppDbContext db, CancellationToken ct) => PlatformOwner.IsOwner(user, config)
                ? Save(db, user, id, request, ct) : Task.FromResult<IResult>(Results.Forbid()));
    }

    private static async Task<IResult> Save(AppDbContext db, ClaimsPrincipal user, long? id,
        SubtypeRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim() ?? "";
        var code = request.Code?.Trim().ToUpperInvariant() ?? "";
        var reason = request.Reason?.Trim() ?? "";
        if (request.BusinessTypeId <= 0 || name.Length is < 2 or > 100 || name.Any(char.IsControl) ||
            code.Length is < 2 or > 40 ||
            code.Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-')) ||
            reason.Length is < 10 or > 200 || request.IsActive is null ||
            (id.HasValue && (request.ExpectedName is null || request.ExpectedIsActive is null)))
            return Results.BadRequest(new { message = "Enter a valid parent, code, name, active status and audit reason (10–200 characters)." });

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (!await db.BusinessTypes.AnyAsync(x => x.Id == request.BusinessTypeId, ct))
                return Results.NotFound();
            var row = id.HasValue
                ? await db.BusinessSubtypes.SingleOrDefaultAsync(x => x.Id == id.Value, ct)
                : new BusinessSubtype { BusinessTypeId = request.BusinessTypeId, Code = code };
            if (row is null) return Results.NotFound();
            if (row.BusinessTypeId != request.BusinessTypeId || row.Code != code)
                return Results.Conflict(new { message = "Subtype parent and code are permanent." });
            if (id.HasValue && (row.Name != request.ExpectedName || row.IsActive != request.ExpectedIsActive))
                return Results.Conflict(new { message = "Subtype changed. Refresh before editing." });
            if (id.HasValue && row.Name == name && row.IsActive == request.IsActive.Value)
                return Results.Ok(new { row.Id, row.BusinessTypeId, row.Code, row.Name, row.IsActive });
            var nameKey = name.ToUpperInvariant();
            if (await db.BusinessSubtypes.AnyAsync(x => x.BusinessTypeId == request.BusinessTypeId &&
                x.Id != row.Id && (x.Code == code || x.Name.ToUpper() == nameKey), ct))
                return Results.Conflict(new { message = "A subtype with this name or code already exists for this business type." });
            var previous = id.HasValue ? AuditValue(row) : null;
            row.Name = name;
            row.IsActive = request.IsActive.Value;
            if (!id.HasValue) db.BusinessSubtypes.Add(row);
            await db.SaveChangesAsync(ct);
            db.PlatformAuditEvents.Add(new PlatformAuditEvent
            {
                ActorUserId = long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!),
                Action = id.HasValue ? "BusinessSubtype.Updated" : "BusinessSubtype.Created",
                TargetType = "BusinessSubtype", TargetId = row.Id,
                Reason = reason, PreviousValue = previous, NewValue = AuditValue(row)
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            var result = new { row.Id, row.BusinessTypeId, row.Code, row.Name, row.IsActive };
            return id.HasValue ? Results.Ok(result) : Results.Created($"/api/platform/business-subtypes?businessTypeId={row.BusinessTypeId}", result);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 or 1205 })
        {
            return Results.Conflict(new { message = "Subtype changed concurrently or already exists. Refresh before retrying." });
        }
        catch (SqlException ex) when (ex.Number == 1205)
        {
            return Results.Conflict(new { message = "Subtype changed concurrently. Refresh before retrying." });
        }
    }

    private static string AuditValue(BusinessSubtype row) => JsonSerializer.Serialize(
        new { row.BusinessTypeId, row.Code, row.Name, row.IsActive });
}
