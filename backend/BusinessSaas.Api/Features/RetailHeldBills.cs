using System.Data;
using System.Security.Claims;
using System.Text.Json;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

// Drafts never participate in sales, stock movements, payments or register totals.
internal static class RetailHeldBills
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int MaxHeld = 50;

    internal static void MapRetailHeldBills(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/held-bills").RequireAuthorization();
        group.MapGet("", List);
        group.MapPost("", Hold);
        group.MapPost("/{id:long}/resume", (long businessId, long id, ResolveRequest request, ClaimsPrincipal user,
            AppDbContext db, IConfiguration config, CancellationToken ct) => Resolve(businessId, id, request, user, db, config, ct, "Resumed"));
        group.MapPost("/{id:long}/cancel", (long businessId, long id, ResolveRequest request, ClaimsPrincipal user,
            AppDbContext db, IConfiguration config, CancellationToken ct) => Resolve(businessId, id, request, user, db, config, ct, "Cancelled"));
    }

    private static IQueryable<RetailHeldBill> Own(AppDbContext db, long businessId, long actor, long locationId) =>
        db.RetailHeldBills.Where(x => x.BusinessId == businessId && x.ActorUserId == actor && x.LocationId == locationId);

    private static bool Actor(ClaimsPrincipal user, out long actor) =>
        long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out actor);

    private static async Task<bool> CanWrite(AppDbContext db, long businessId, CancellationToken ct)
    {
        var subscription = await db.BusinessSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == businessId, ct);
        return subscription is not null && SubscriptionAccess.CanOperate(subscription, DateTime.UtcNow);
    }

    private static async Task<IResult> List(long businessId, long locationId, ClaimsPrincipal user, AppDbContext db, CancellationToken ct)
    {
        if (!Actor(user, out var actor) || await RetailCashSales.Shop(db, businessId, actor, locationId, cancellationToken: ct) is null)
            return Results.NotFound();
        var items = await Own(db, businessId, actor, locationId).AsNoTracking().Where(x => x.Status == "Held")
            .OrderByDescending(x => x.Id).Take(MaxHeld).Select(x => new { x.Id, x.LocationId, x.CustomerId, x.Total, x.CreatedAtUtc, x.Status }).ToListAsync(ct);
        return Results.Ok(items);
    }

    private static async Task<IResult> Hold(long businessId, HoldRequest request, ClaimsPrincipal user,
        AppDbContext db, IConfiguration config, CancellationToken ct)
    {
        var key = request.RequestKey?.Trim() ?? "";
        if (key.Length is < 16 or > 80 || request.CustomerId is <= 0 || request.Items is null ||
            !RetailCashSales.ValidSaleItems(request.Items))
            return Results.BadRequest(new { message = "Enter a valid draft basket and request key." });
        if (!Actor(user, out var actor)) return Results.NotFound();
        var itemsJson = JsonSerializer.Serialize(request.Items.OrderBy(x => x.ProductId), Json);
        if (itemsJson.Length > 40000) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var shop = await RetailCashSales.Shop(db, businessId, actor, request.LocationId, cancellationToken: ct);
            if (shop is null) return Results.NotFound();
            var prior = await db.RetailHeldBills.AsNoTracking().SingleOrDefaultAsync(x =>
                x.BusinessId == businessId && x.ActorUserId == actor && x.RequestKey == key, ct);
            if (prior is not null)
                return prior.LocationId == request.LocationId && prior.CustomerId == request.CustomerId &&
                    prior.DiscountAmount == request.DiscountAmount &&
                    (!request.PricingRevision.HasValue || prior.PricingRevision == request.PricingRevision) &&
                    JsonSerializer.Deserialize<List<RetailCashSales.Item>>(prior.ItemsJson, Json)!
                        .SequenceEqual(request.Items.OrderBy(x => x.ProductId))
                    ? Results.Ok(Confirmation(prior))
                    : Results.Conflict(new { message = "Held bill request key already belongs to another draft." });
            if (!await CanWrite(db, businessId, ct)) return Results.StatusCode(403);
            if (request.CustomerId is long customerId && !await db.RetailCustomers.AnyAsync(x =>
                x.BusinessId == businessId && x.Id == customerId && x.IsActive, ct))
                return Results.BadRequest(new { message = "Select an active customer in this business." });
            if (await Own(db, businessId, actor, request.LocationId).CountAsync(x => x.Status == "Held", ct) >= MaxHeld)
                return Results.Conflict(new { message = "Resume or cancel a held bill before saving another." });
            // Reuse canonical price/unit/quantity validation on a transient, untracked object.
            var basket = new RetailCashSale();
            var invalid = await RetailCashSales.BuildSaleLines(db, businessId, request.Items, basket, config);
            if (invalid is not null) return invalid;
            if (InventoryPolicy.HasUntrackedLines(basket)) return InventoryPolicy.PendingWorkflow();
            var (pricingError, _) = await RetailCashSales.ApplyPricing(db, shop, request.LocationId,
                basket, request.Items, request.PricingRevision, request.DiscountAmount);
            if (pricingError is not null) return pricingError;
            // The persisted held-draft invariant requires a strictly positive total.
            // A fully discounted basket may still use the existing checkout workflow.
            if (basket.Total <= 0m)
                return Results.BadRequest(new { code = "HELD_BILL_TOTAL_REQUIRED",
                    message = "A held bill must have a positive total." });
            var bill = new RetailHeldBill { BusinessId = businessId, LocationId = request.LocationId,
                ActorUserId = actor, CustomerId = request.CustomerId, RequestKey = key, ItemsJson = itemsJson, Total = basket.Total,
                PricingRevision = basket.PricingRevision, DiscountAmount = basket.DiscountAmount };
            db.RetailHeldBills.Add(bill);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(Confirmation(bill));
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error) ||
            error is DbUpdateException update && RetailModule.IsDuplicateKey(update))
        { return Results.Conflict(new { message = "Held bill is being saved. Retry the same request." }); }
    }

    private static async Task<IResult> Resolve(long businessId, long id, ResolveRequest request,
        ClaimsPrincipal user, AppDbContext db, IConfiguration config, CancellationToken ct, string status)
    {
        var key = request.RequestKey?.Trim() ?? "";
        if (key.Length is < 16 or > 80) return Results.BadRequest();
        if (!Actor(user, out var actor)) return Results.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (await RetailCashSales.Shop(db, businessId, actor, request.LocationId, cancellationToken: ct) is null)
                return Results.NotFound();
            var bill = await Own(db, businessId, actor, request.LocationId).SingleOrDefaultAsync(x => x.Id == id, ct);
            if (bill is null) return Results.NotFound();
            if (bill.Status != "Held")
                return bill.Status == status && bill.ResolutionKey == key ? Results.Ok(await Resolution(bill, db, config, ct)) :
                    Results.Conflict(new { message = "This held bill has already been resolved." });
            if (!await CanWrite(db, businessId, ct)) return Results.StatusCode(403);
            // Build the response before committing so a failed read cannot consume a draft.
            bill.Status = status;
            bill.ResolutionKey = key;
            bill.ResolvedAtUtc = DateTime.UtcNow;
            var response = await Resolution(bill, db, config, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(response);
        }
        catch (Exception error) when (StockPosting.IsSqlConflict(error))
        { return Results.Conflict(new { message = "Held bill is being updated. Retry the same request." }); }
    }

    private static async Task<object> Resolution(RetailHeldBill x, AppDbContext db, IConfiguration config, CancellationToken ct)
    {
        if (x.Status != "Resumed") return Confirmation(x);
        var items = JsonSerializer.Deserialize<List<RetailCashSales.Item>>(x.ItemsJson, Json)!;
        var ids = items.Select(item => item.ProductId).ToArray();
        var products = await RetailCashSales.ReadCheckoutProducts(db, db.RetailProducts.AsNoTracking().Where(p =>
            p.BusinessId == x.BusinessId && ids.Contains(p.Id) && p.IsActive && p.SalePrice > 0 && p.TaxClassification == ""),
            x.BusinessId, x.LocationId, config, ct);
        var customer = await db.RetailCustomers.AsNoTracking().Where(c => c.BusinessId == x.BusinessId && c.Id == x.CustomerId && c.IsActive)
            .Select(c => new { c.Id, c.Name, c.Phone }).SingleOrDefaultAsync(ct);
        return new { x.Id, x.LocationId, x.CustomerId, x.Status, x.Total, x.CreatedAtUtc, x.RequestKey,
            x.ResolutionKey, x.PricingRevision, x.DiscountAmount, items, products, customer };
    }

    private static object Confirmation(RetailHeldBill x) => new { x.Id, x.LocationId, x.CustomerId, x.Status,
        x.Total, x.CreatedAtUtc, x.RequestKey, x.ResolutionKey, x.PricingRevision, x.DiscountAmount,
        items = JsonSerializer.Deserialize<List<RetailCashSales.Item>>(x.ItemsJson, Json) };

    internal sealed record HoldRequest(long LocationId, string? RequestKey, long? CustomerId, List<RetailCashSales.Item>? Items,
        int? PricingRevision = null, decimal DiscountAmount = 0m);
    internal sealed record ResolveRequest(long LocationId, string? RequestKey);
}
