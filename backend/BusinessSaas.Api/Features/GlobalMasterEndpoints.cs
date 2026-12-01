using System.Data;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

internal static class GlobalMasterEndpoints
{
    private sealed class MasterRow
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string NameKey { get; init; } = "";
        public bool IsActive { get; init; }
        public long? ParentId { get; init; }
        public string? Code { get; init; }
    }
    private sealed record MasterRequest(string? Name, bool? IsActive, long? ParentId, string? Code);

    internal static void MapGlobalMasterEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/platform/global-masters/{kind}").RequireAuthorization();
        group.MapGet("", async (string kind, string? search, long? afterId, int? level, long? parentId, long? id, bool? activeOnly,
            ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
        {
            if (!PlatformOwner.IsOwner(user, config)) return Results.Forbid();
            var term = Clean(search).ToUpperInvariant();
            if (term.Length > 80 || afterId is < 0 || parentId is <= 0 || level is < 1 or > 3 || id is <= 0)
                return Results.BadRequest();
            IQueryable<MasterRow> rows;
            if (kind == "categories")
            {
                var q = db.GlobalCategories.AsNoTracking();
                if (level == 1) q = q.Where(x => x.ParentId == null);
                if (level == 2) q = q.Where(x => x.ParentId != null && db.GlobalCategories.Any(p => p.Id == x.ParentId && p.ParentId == null));
                if (level == 3) q = q.Where(x => x.ParentId != null && db.GlobalCategories.Any(p => p.Id == x.ParentId && p.ParentId != null));
                if (parentId.HasValue) q = q.Where(x => x.ParentId == parentId);
                rows = q.Select(x => new MasterRow { Id = x.Id, Name = x.Name, NameKey = x.NameKey, IsActive = x.IsActive, ParentId = x.ParentId, Code = null });
            }
            else if (kind == "brands") rows = db.GlobalBrands.AsNoTracking().Select(x => new MasterRow { Id = x.Id, Name = x.Name, NameKey = x.NameKey, IsActive = x.IsActive, ParentId = null, Code = null });
            else if (kind == "units") rows = db.GlobalUnits.AsNoTracking().Select(x => new MasterRow { Id = x.Id, Name = x.Name, NameKey = x.NameKey, IsActive = x.IsActive, ParentId = null, Code = x.Code });
            else return Results.NotFound();
            if (activeOnly == true) rows = rows.Where(x => x.IsActive);
            if (id.HasValue) rows = rows.Where(x => x.Id == id);
            if (term.Length > 0) rows = rows.Where(x => x.NameKey.StartsWith(term) || (x.Code != null && x.Code.StartsWith(term)));
            if (afterId.HasValue) rows = rows.Where(x => x.Id > afterId);
            var items = await rows.OrderBy(x => x.Id).Take(21).ToListAsync(ct);
            var more = items.Count > 20;
            if (more) items.RemoveAt(20);
            var ancestors = new Dictionary<long, GlobalCategory>();
            if (kind == "categories")
            {
                var parentIds = items.Where(x => x.ParentId.HasValue).Select(x => x.ParentId!.Value).Distinct().ToArray();
                if (parentIds.Length > 0)
                {
                    var parents = await db.GlobalCategories.AsNoTracking().Where(x => parentIds.Contains(x.Id)).ToListAsync(ct);
                    foreach (var parent in parents) ancestors[parent.Id] = parent;
                    var grandIds = parents.Where(x => x.ParentId.HasValue).Select(x => x.ParentId!.Value).Distinct().ToArray();
                    if (grandIds.Length > 0)
                        foreach (var grand in await db.GlobalCategories.AsNoTracking().Where(x => grandIds.Contains(x.Id)).ToListAsync(ct))
                            ancestors[grand.Id] = grand;
                }
            }
            string Path(MasterRow item)
            {
                var path = item.Name;
                var ancestorId = item.ParentId;
                for (var depth = 0; depth < 2 && ancestorId.HasValue && ancestors.TryGetValue(ancestorId.Value, out var parent); depth++)
                {
                    path = parent.Name + " / " + path; ancestorId = parent.ParentId;
                }
                return path;
            }
            return Results.Ok(new { items = items.Select(x => new { x.Id, x.Name, x.IsActive, x.ParentId, x.Code, path = Path(x) }),
                nextAfterId = more ? items[^1].Id : (long?)null });
        });
        group.MapPost("", (string kind, MasterRequest request, ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, config) ? Save(kind, null, request, db, ct) : Task.FromResult<IResult>(Results.Forbid()));
        group.MapPut("/{id:long}", (string kind, long id, MasterRequest request, ClaimsPrincipal user, IConfiguration config, AppDbContext db, CancellationToken ct) =>
            PlatformOwner.IsOwner(user, config) ? Save(kind, id, request, db, ct) : Task.FromResult<IResult>(Results.Forbid()));
    }

    internal static string Clean(string? value) => string.Join(" ", (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    internal static bool ValidUnit(string code) => code.Length is >= 1 and <= 12 && code.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');

    private static async Task<IResult> Save(string kind, long? id, MasterRequest input, AppDbContext db, CancellationToken ct)
    {
        var name = Clean(input.Name);
        var key = name.ToUpperInvariant();
        var active = input.IsActive ?? true;
        if (name.Length < 2 || key.Length > (kind == "units" ? 60 : 80) || (id.HasValue && input.IsActive is null))
            return Results.BadRequest(new { message = "Enter a valid name and status." });
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            long savedId;
            if (kind == "categories")
            {
                var item = id.HasValue ? await db.GlobalCategories.SingleOrDefaultAsync(x => x.Id == id, ct) : new GlobalCategory { ParentId = input.ParentId };
                if (item is null) return Results.NotFound();
                if (id.HasValue && item.ParentId != input.ParentId)
                    return Results.Conflict(new { message = "Category parent is fixed. Create a new classification instead." });
                var depth = 0;
                for (var parentId = input.ParentId; parentId.HasValue;)
                {
                    var parent = await db.GlobalCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == parentId, ct);
                    if (parent is null || !parent.IsActive || ++depth > 2) return Results.BadRequest(new { message = "Select an active parent within three levels." });
                    parentId = parent.ParentId;
                }
                if (await db.GlobalCategories.AnyAsync(x => x.Id != item.Id && x.ParentId == item.ParentId && x.NameKey == key, ct))
                    return Duplicate();
                if (id.HasValue && ((item.Name != name && (await db.GlobalProducts.AnyAsync(x => x.GlobalCategoryId == id, ct) ||
                    await db.RetailCategories.AnyAsync(x => x.GlobalCategoryId == id, ct))) ||
                    (!active && (await db.GlobalCategories.AnyAsync(x => x.ParentId == id && x.IsActive, ct) ||
                    await db.GlobalProducts.AnyAsync(x => x.GlobalCategoryId == id && x.IsActive, ct)))))
                    return InUse();
                item.Name = name; item.NameKey = key; item.IsActive = active;
                if (!id.HasValue) db.GlobalCategories.Add(item);
                await db.SaveChangesAsync(ct); savedId = item.Id;
            }
            else if (kind == "brands")
            {
                var item = id.HasValue ? await db.GlobalBrands.SingleOrDefaultAsync(x => x.Id == id, ct) : new GlobalBrand();
                if (item is null) return Results.NotFound();
                if (await db.GlobalBrands.AnyAsync(x => x.Id != item.Id && x.NameKey == key, ct)) return Duplicate();
                if (id.HasValue && ((item.Name != name && (await db.GlobalProducts.AnyAsync(x => x.GlobalBrandId == id, ct) ||
                    await db.RetailBrands.AnyAsync(x => x.GlobalBrandId == id, ct))) ||
                    (!active && await db.GlobalProducts.AnyAsync(x => x.GlobalBrandId == id && x.IsActive, ct)))) return InUse();
                item.Name = name; item.NameKey = key; item.IsActive = active;
                if (!id.HasValue) db.GlobalBrands.Add(item);
                await db.SaveChangesAsync(ct); savedId = item.Id;
            }
            else if (kind == "units")
            {
                var code = Clean(input.Code).ToUpperInvariant();
                if (!ValidUnit(code)) return Results.BadRequest(new { message = "Unit code must contain 1–12 letters, digits or hyphens." });
                var item = id.HasValue ? await db.GlobalUnits.SingleOrDefaultAsync(x => x.Id == id, ct) : new GlobalUnit();
                if (item is null) return Results.NotFound();
                if (await db.GlobalUnits.AnyAsync(x => x.Id != item.Id && (x.NameKey == key || x.Code == code), ct)) return Duplicate();
                if (id.HasValue && (((item.Name != name || item.Code != code) && (await db.GlobalProducts.AnyAsync(x => x.GlobalUnitId == id, ct) ||
                    await db.RetailUnits.AnyAsync(x => x.GlobalUnitId == id, ct))) ||
                    (!active && await db.GlobalProducts.AnyAsync(x => x.GlobalUnitId == id && x.IsActive, ct)))) return InUse();
                item.Name = name; item.NameKey = key; item.Code = code; item.IsActive = active;
                if (!id.HasValue) db.GlobalUnits.Add(item);
                await db.SaveChangesAsync(ct); savedId = item.Id;
            }
            else return Results.NotFound();
            await tx.CommitAsync(ct);
            return id.HasValue ? Results.Ok(new { id = savedId }) : Results.Created("/api/platform/global-masters/" + kind + "?id=" + savedId, new { id = savedId });
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error) || error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
        { return Duplicate(); }
    }

    private static IResult Duplicate() => Results.Conflict(new { message = "A matching master exists or was changed concurrently. Reload and review." });
    private static IResult InUse() => Results.Conflict(new { message = "This master is in use. Its identity cannot change and active dependants must be deactivated first." });
}
