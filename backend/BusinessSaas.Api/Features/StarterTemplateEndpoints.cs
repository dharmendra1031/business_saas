using System.Data;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

internal static class StarterTemplateEndpoints
{
    private const int MaxProducts = 500;
    private sealed record TemplateRequest(string? Name, bool IsActive, int? ExpectedRevision, long[]? ProductIds);

    internal static void MapStarterTemplateEndpoints(this WebApplication app)
    {
        var platform = app.MapGroup("/api/platform/starter-templates").RequireAuthorization();
        platform.MapGet("", (string? search, long? afterId, ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, config) ? List(db, null, search, afterId, ct) : Task.FromResult<IResult>(Results.Forbid()));
        platform.MapGet("/{id:long}", (long id, ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, config) ? Detail(db, id, null, ct) : Task.FromResult<IResult>(Results.Forbid()));
        platform.MapPost("", (TemplateRequest request, ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, config) ? Save(db, null, request, user, ct) : Task.FromResult<IResult>(Results.Forbid()));
        platform.MapPut("/{id:long}", (long id, TemplateRequest request, ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, config) ? Save(db, id, request, user, ct) : Task.FromResult<IResult>(Results.Forbid()));

        var business = app.MapGroup("/api/businesses/{businessId:long}/starter-templates").RequireAuthorization();
        business.MapGet("", async (long businessId, string? search, long? afterId, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, false, ct);
            return denied ?? await List(db, businessId, search, afterId, ct);
        });
        business.MapGet("/{id:long}", async (long businessId, long id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, false, ct);
            return denied ?? await Detail(db, id, businessId, ct);
        });
    }

    private static async Task<IResult> List(AppDbContext db, long? businessId, string? search, long? afterId, CancellationToken ct)
    {
        var term = GlobalMasterEndpoints.Clean(search).ToUpperInvariant();
        if (term.Length > 100 || afterId is < 0) return Results.BadRequest(new { message = "Invalid template search." });
        var query = db.StarterTemplates.AsNoTracking();
        if (businessId.HasValue) query = query.Where(x => x.IsActive);
        if (term.Length > 0) query = query.Where(x => x.NameKey.StartsWith(term));
        if (afterId.HasValue) query = query.Where(x => x.Id > afterId.Value);
        var items = await query.OrderBy(x => x.Id).Take(21).Select(x => new
        {
            x.Id, x.Name, x.IsActive, x.Revision,
            ProductCount = db.StarterTemplateProducts.Count(p => p.StarterTemplateId == x.Id &&
                (!businessId.HasValue || (db.GlobalProducts.Any(g => g.Id == p.GlobalProductId && g.IsActive) &&
                 !db.RetailProducts.Any(local => local.BusinessId == businessId && local.GlobalProductId == p.GlobalProductId))))
        }).ToListAsync(ct);
        var more = items.Count > 20;
        if (more) items.RemoveAt(20);
        return Results.Ok(new { items, nextAfterId = more ? items[^1].Id : (long?)null });
    }

    private static async Task<IResult> Detail(AppDbContext db, long id, long? businessId, CancellationToken ct)
    {
        // Consistent revision and membership snapshot.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var template = await db.StarterTemplates.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && (!businessId.HasValue || x.IsActive), ct);
        if (template is null) return Results.NotFound();
        var items = await (from link in db.StarterTemplateProducts.AsNoTracking()
                           join product in db.GlobalProducts.AsNoTracking() on link.GlobalProductId equals product.Id
                           where link.StarterTemplateId == id && (!businessId.HasValue || (product.IsActive &&
                               !db.RetailProducts.Any(local => local.BusinessId == businessId && local.GlobalProductId == product.Id)))
                           orderby product.NameKey, product.Id
                           select new { product.Id, product.Name, product.Barcode, product.Brand, product.Category,
                               product.PackSize, product.Unit, product.Revision, product.IsActive, product.ImageUrl })
                          .Take(MaxProducts + 1).ToListAsync(ct);
        if (items.Count > MaxProducts) return Results.Conflict(new { message = "Template exceeds the supported size. Review its membership." });
        await tx.CommitAsync(ct);
        return Results.Ok(new { template.Id, template.Name, template.IsActive, template.Revision, items });
    }

    private static async Task<IResult> Save(AppDbContext db, long? id, TemplateRequest request, ClaimsPrincipal user, CancellationToken ct)
    {
        var name = GlobalMasterEndpoints.Clean(request.Name);
        var key = name.ToUpperInvariant();
        var ids = request.ProductIds;
        if (name.Length < 2 || key.Length > 100 || ids is null || ids.Length > MaxProducts ||
            ids.Any(x => x <= 0) || ids.Distinct().Count() != ids.Length || (request.IsActive && ids.Length == 0) ||
            (id.HasValue && request.ExpectedRevision is null))
            return Results.BadRequest(new { message = "Enter a template name and up to 500 distinct products. An active template requires products." });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var template = id.HasValue ? await db.StarterTemplates.SingleOrDefaultAsync(x => x.Id == id, ct) : new StarterTemplate();
            if (template is null) return Results.NotFound();
            if (id.HasValue && template.Revision != request.ExpectedRevision)
                return Results.Conflict(new { message = "Template changed. Reload before editing." });
            if (await db.StarterTemplates.AnyAsync(x => x.Id != template.Id && x.NameKey == key, ct))
                return Results.Conflict(new { message = "Template name already exists." });
            var current = id.HasValue
                ? await db.StarterTemplateProducts.Where(x => x.StarterTemplateId == id).ToListAsync(ct)
                : new List<StarterTemplateProduct>();
            var currentIds = current.Select(x => x.GlobalProductId).ToHashSet();
            var desired = ids.ToHashSet();
            var additions = ids.Where(x => !currentIds.Contains(x)).ToArray();
            if (await db.GlobalProducts.CountAsync(x => additions.Contains(x.Id) && x.IsActive, ct) != additions.Length)
                return Results.Conflict(new { message = "A selected catalogue product is missing or inactive. Review the selection." });
            if (request.IsActive && !await db.GlobalProducts.AnyAsync(x => ids.Contains(x.Id) && x.IsActive, ct))
                return Results.Conflict(new { message = "Select at least one active product." });

            template.Name = name; template.NameKey = key; template.IsActive = request.IsActive;
            template.Revision++;
            if (!id.HasValue) db.StarterTemplates.Add(template);
            await db.SaveChangesAsync(ct);
            db.StarterTemplateProducts.RemoveRange(current.Where(x => !desired.Contains(x.GlobalProductId)));
            db.StarterTemplateProducts.AddRange(additions.Select(productId => new StarterTemplateProduct
                { StarterTemplateId = template.Id, GlobalProductId = productId }));
            db.PlatformAuditEvents.Add(new PlatformAuditEvent
            {
                ActorUserId = long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!),
                Action = id.HasValue ? "StarterTemplate.Updated" : "StarterTemplate.Created",
                TargetType = "StarterTemplate", TargetId = template.Id,
                NewValue = $"Revision:{template.Revision};Active:{template.IsActive};ProductCount:{ids.Length}"
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return id.HasValue ? Results.Ok(new { template.Id, template.Revision }) :
                Results.Created($"/api/platform/starter-templates/{template.Id}", new { template.Id, template.Revision });
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error) || error is DbUpdateConcurrencyException ||
            error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
        {
            return Results.Conflict(new { message = "Template changed concurrently or name already exists. Reload and review." });
        }
    }
}
