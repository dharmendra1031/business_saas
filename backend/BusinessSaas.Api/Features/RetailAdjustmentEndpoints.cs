using System.Data;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class RetailAdjustmentEndpoints
{
    private const int PageSize = 20;

    public static void MapRetailAdjustmentEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/stock/locations/{locationId:long}/adjustments")
            .RequireAuthorization();

        group.MapGet("", async (long businessId, long locationId, int? page,
            ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
        {
            var denied = await RetailStockEndpoints.CheckLocation(db, user, businessId, locationId, false, cancellationToken);
            if (denied is not null) return denied;
            var showCost = await RetailBillingSettingsEndpoints.OwnerId(db, businessId, user, cancellationToken) is not null;

            var currentPage = page ?? 1;
            if (currentPage is < 1 or > 100000)
                return Results.BadRequest(new { message = "Invalid page." });

            var query = from adjustment in db.RetailStockAdjustments.AsNoTracking()
                        join product in db.RetailProducts.AsNoTracking()
                            on adjustment.ProductId equals product.Id
                        where adjustment.BusinessId == businessId
                              && adjustment.LocationId == locationId
                              && product.BusinessId == businessId
                        select new
                        {
                            adjustment.Id,
                            adjustment.ProductId,
                            product.Name,
                            product.Sku,
                            adjustment.SystemQuantity,
                            adjustment.CountedQuantity,
                            Difference = adjustment.CountedQuantity - adjustment.SystemQuantity,
                            adjustment.Reason,
                            adjustment.Remarks,
                            adjustment.Status,
                            adjustment.RequestedByUserId,
                            adjustment.RequestedAtUtc,
                            adjustment.ReviewedByUserId,
                            adjustment.ReviewedAtUtc,
                            adjustment.ReviewRemarks,
                            adjustment.PostedByUserId,
                            adjustment.PostedAtUtc,
                            PostedUnitCost = showCost ? adjustment.PostedUnitCost : null,
                            CostEvidence = showCost ? adjustment.CostEvidence : null
                        };

            var total = await query.CountAsync(cancellationToken);
            var items = await query.OrderByDescending(x => x.Id)
                .Skip((currentPage - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
            return Results.Ok(new { items, total, page = currentPage, pageSize = PageSize });
        });

        group.MapPost("", async (long businessId, long locationId, CreateAdjustment request,
            ClaimsPrincipal user, AppDbContext db) =>
        {
            var denied = await RetailStockEndpoints.CheckLocation(db, user, businessId, locationId, true);
            if (denied is not null) return denied;

            var reason = request.Reason?.Trim() ?? "";
            var remarks = request.Remarks?.Trim();
            if (request.ProductId <= 0 || !IsQuantity(request.SystemQuantity) ||
                !IsQuantity(request.CountedQuantity) ||
                reason is not ("Physical Count" or "Damage" or "Expiry" or "Loss" or "Other") ||
                remarks?.Length > 500)
                return Results.BadRequest(new { message = "Enter valid quantities, reason and remarks." });

            if (request.SystemQuantity == request.CountedQuantity)
                return Results.BadRequest(new { message = "No difference found in the stock count." });

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var mode = await db.RetailProducts.AsNoTracking().Where(x => x.Id == request.ProductId &&
                    x.BusinessId == businessId && x.IsActive).Select(x => x.InventoryMode).SingleOrDefaultAsync();
                if (mode is null) return Results.NotFound();
                if (mode != "StockManaged")
                    return Results.Conflict(new { code = "STOCK_MANAGEMENT_REQUIRED",
                        message = "Stock adjustments require a stock-managed product." });

                var current = await db.RetailStockBalances.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.LocationId == locationId
                        && x.ProductId == request.ProductId)
                    .Select(x => (decimal?)x.Quantity).SingleOrDefaultAsync();

                if (current is null)
                    return Results.Conflict(new { message = "Post opening stock before creating an adjustment." });
                if (current.Value != request.SystemQuantity)
                    return Results.Conflict(new { message = "Stock changed. Reload and recount before submitting." });

                var actor = UserId(user);
                var latestMovement = await db.RetailStockMovements.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == request.ProductId)
                    .OrderByDescending(x => x.Id).Select(x => (DateTime?)x.PostedAtUtc).FirstOrDefaultAsync();
                // Reuse only a count from the current stock history, not an obsolete equal quantity.
                var existing = await db.RetailStockAdjustments.AsNoTracking()
                    .Where(x => x.BusinessId == businessId && x.LocationId == locationId &&
                        x.ProductId == request.ProductId && x.RequestedByUserId == actor &&
                        x.SystemQuantity == request.SystemQuantity && x.CountedQuantity == request.CountedQuantity &&
                        x.Reason == reason && x.Remarks == remarks &&
                        (latestMovement == null || x.RequestedAtUtc > latestMovement.Value) &&
                        (x.Status == "Pending Approval" || x.Status == "Approved"))
                    .OrderByDescending(x => x.Id).FirstOrDefaultAsync();
                if (existing is not null)
                {
                    await transaction.CommitAsync();
                    return Results.Ok(new { existing.Id, existing.Status, existing.SystemQuantity, existing.CountedQuantity });
                }

                var adjustment = new RetailStockAdjustment
                {
                    BusinessId = businessId,
                    LocationId = locationId,
                    ProductId = request.ProductId,
                    SystemQuantity = current.Value,
                    CountedQuantity = request.CountedQuantity,
                    Reason = reason,
                    Remarks = remarks,
                    RequestedByUserId = actor
                };
                db.RetailStockAdjustments.Add(adjustment);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return Results.Created(
                    $"/api/businesses/{businessId}/stock/locations/{locationId}/adjustments/{adjustment.Id}",
                    new { adjustment.Id, adjustment.Status, adjustment.SystemQuantity,
                        adjustment.CountedQuantity });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Stock or adjustment is being updated. Refresh and retry." });
            }
        });

        group.MapPost("/{adjustmentId:long}/review", async (long businessId, long locationId,
            long adjustmentId, ReviewAdjustment request, ClaimsPrincipal user, AppDbContext db) =>
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                locationId: locationId, ownerOnly: true);
            if (denied is not null) return denied;

            var remarks = request.Remarks?.Trim();
            if (remarks?.Length > 500 || (!request.Approve && string.IsNullOrWhiteSpace(remarks)))
                return Results.BadRequest(new { message = "Provide a reason when rejecting an adjustment." });

            var updated = await db.RetailStockAdjustments
                .Where(x => x.BusinessId == businessId && x.LocationId == locationId
                    && x.Id == adjustmentId && x.Status == "Pending Approval")
                .ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.Status, request.Approve ? "Approved" : "Rejected")
                    .SetProperty(x => x.ReviewedByUserId, UserId(user))
                    .SetProperty(x => x.ReviewedAtUtc, DateTime.UtcNow)
                    .SetProperty(x => x.ReviewRemarks, remarks));
            if (updated != 0)
                return Results.Ok(new { id = adjustmentId,
                    status = request.Approve ? "Approved" : "Rejected" });

            if (!await db.RetailStockAdjustments.AsNoTracking().AnyAsync(x =>
                    x.Id == adjustmentId && x.BusinessId == businessId && x.LocationId == locationId))
                return Results.NotFound();
            return Results.Conflict(new { message = "This adjustment has already been reviewed." });
        });

        group.MapPost("/{adjustmentId:long}/post", async (long businessId, long locationId,
            long adjustmentId, PostAdjustment? request, ClaimsPrincipal user, AppDbContext db) =>
        {
            var denied = await RetailMasterEndpoints.CheckAccess(db, user, businessId, true,
                locationId: locationId, ownerOnly: true);
            if (denied is not null) return denied;

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var adjustment = await db.RetailStockAdjustments.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == adjustmentId &&
                        x.BusinessId == businessId && x.LocationId == locationId);
                if (adjustment is null) return Results.NotFound();
                var unitCost = request?.UnitCost;
                var evidence = request?.CostEvidence?.Trim();
                if (string.IsNullOrEmpty(evidence)) evidence = null;
                if (adjustment.Status == "Posted")
                    return adjustment.PostedUnitCost == unitCost &&
                        (string.IsNullOrEmpty(adjustment.CostEvidence) ? null : adjustment.CostEvidence) == evidence
                        ? Results.Ok(new { adjustment.Id, adjustment.Status })
                        : Results.Conflict(new { code = "ADJUSTMENT_POST_CHANGED",
                            message = "This adjustment was already posted with different cost details. Review the original stock movement." });
                if (adjustment.Status != "Approved")
                    return Results.Conflict(new { message = "Approve this adjustment before posting." });

                if (!await db.RetailProducts.AsNoTracking().AnyAsync(x =>
                    x.Id == adjustment.ProductId && x.BusinessId == businessId && x.IsActive && x.InventoryMode == "StockManaged"))
                    return Results.Conflict(new { message = "This product is no longer active or stock-managed." });

                // Quantity alone cannot detect a dispatch and return that restore the same balance.
                if (await db.RetailStockMovements.AsNoTracking().AnyAsync(x =>
                    x.BusinessId == businessId && x.LocationId == locationId &&
                    x.ProductId == adjustment.ProductId && x.PostedAtUtc >= adjustment.RequestedAtUtc))
                    return Results.Conflict(new { code = "ADJUSTMENT_STALE_COUNT",
                        message = "Stock moved since the count. Recount and create a new adjustment." });

                var postedAt = DateTime.UtcNow;
                var change = adjustment.CountedQuantity - adjustment.SystemQuantity;
                if (unitCost.HasValue && (change <= 0 || unitCost is < 0 or > 99999999999999.9999m ||
                    decimal.Round(unitCost.Value, 4) != unitCost || evidence?.Length is not (>= 1 and <= 500)))
                    return Results.BadRequest(new { message = "Enter a valid cost and its source for a positive adjustment." });
                if (!unitCost.HasValue && !string.IsNullOrEmpty(evidence))
                    return Results.BadRequest(new { message = "Enter the unit cost supported by the cost source." });

                decimal? incomingValue = unitCost * change;
                if (change > 0 && !unitCost.HasValue && adjustment.SystemQuantity > 0)
                {
                    var currentValue = await db.RetailStockBalances.AsNoTracking().Where(x =>
                        x.BusinessId == businessId && x.LocationId == locationId &&
                        x.ProductId == adjustment.ProductId && x.Quantity == adjustment.SystemQuantity)
                        .Select(x => x.InventoryValue).SingleOrDefaultAsync();
                    var average = currentValue / adjustment.SystemQuantity;
                    if (average > StockPosting.MaxValue / change)
                        return Results.BadRequest(new { message = "Adjustment exceeds the supported stock value." });
                    incomingValue = average * change;
                }
                var balanceAfter = await StockPosting.ApplyAsync(db, businessId, locationId,
                    adjustment.ProductId, change,
                    "Adjustment", adjustment.Id, UserId(user), adjustment.SystemQuantity,
                    adjustment.Reason, incomingValue);
                if (balanceAfter is null)
                    return Results.Conflict(new { message = "Stock changed since the count. Create a new adjustment." });

                var posted = await db.RetailStockAdjustments
                    .Where(x => x.Id == adjustmentId && x.BusinessId == businessId &&
                        x.LocationId == locationId && x.Status == "Approved")
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(x => x.Status, "Posted")
                        .SetProperty(x => x.PostedByUserId, UserId(user))
                        .SetProperty(x => x.PostedUnitCost, unitCost)
                        .SetProperty(x => x.CostEvidence, evidence)
                        .SetProperty(x => x.PostedAtUtc, postedAt));
                if (posted != 1)
                    return Results.Conflict(new { message = "This adjustment was already processed." });

                await transaction.CommitAsync();
                return Results.Ok(new { adjustment.Id, status = "Posted",
                    adjustment.SystemQuantity, adjustment.CountedQuantity });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Stock is being updated. Refresh and retry." });
            }

        });
    }

    private static bool IsQuantity(decimal value) =>
        value is >= 0m and <= 9999999999.999m &&
        decimal.Round(value, 3) == value;

    private static long UserId(ClaimsPrincipal user) =>
        long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private sealed record CreateAdjustment(long ProductId, decimal SystemQuantity,
        decimal CountedQuantity, string? Reason, string? Remarks);
    private sealed record ReviewAdjustment(bool Approve, string? Remarks);
    private sealed record PostAdjustment(decimal? UnitCost, string? CostEvidence);
}
