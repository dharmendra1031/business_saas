using System.Data;
using System.Data.Common;
using System.Security.Claims;
using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class RetailStockEndpoints
{
    private const int PageSize = 20;

    public static void MapRetailStockEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/businesses/{businessId:long}/stock")
            .RequireAuthorization();

        RetailStockTransfers.Map(group);

        group.MapGet("/locations/{locationId:long}", async (long businessId, long locationId,
            string? search, int? page, bool? alertsOnly, bool? openingOnly, ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
        {
            var denied = await CheckLocation(db, user, businessId, locationId, false, cancellationToken);
            if (denied is not null) return denied;

            var currentPage = page ?? 1;
            var term = search?.Trim().ToUpperInvariant() ?? "";
            if (currentPage is < 1 or > 100000 || term.Length > 100)
                return Results.BadRequest(new { message = "Invalid page or search." });

            var products = db.RetailProducts.AsNoTracking()
                .Where(x => x.BusinessId == businessId && x.InventoryMode == "StockManaged");
            if (term.Length > 0)
                products = products.Where(x => x.Name.ToUpper().Contains(term) ||
                    x.Sku.Contains(term) || x.Barcode != null && x.Barcode.Contains(term));
            if (openingOnly is true)
                products = products.Where(product => product.IsActive && !db.RetailStockBalances.Any(balance =>
                    balance.BusinessId == businessId && balance.LocationId == locationId && balance.ProductId == product.Id));
            if (alertsOnly is true)
                products = products.Where(product => product.IsActive &&
                    product.ReorderLevel.HasValue &&
                    db.RetailStockBalances.Any(balance =>
                        balance.BusinessId == businessId &&
                        balance.LocationId == locationId &&
                        balance.ProductId == product.Id &&
                        balance.Quantity <= product.ReorderLevel.Value));

            var total = await products.CountAsync(cancellationToken);
            var pageQuery = products.OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Skip((currentPage - 1) * PageSize).Take(PageSize);

            var items = await (from product in pageQuery
                               join balance in db.RetailStockBalances.AsNoTracking()
                                       .Where(x => x.BusinessId == businessId && x.LocationId == locationId)
                                   on product.Id equals balance.ProductId into balances
                               from balance in balances.DefaultIfEmpty()
                               select new
                               {
                                   product.Id,
                                   product.Name,
                                   product.Sku,
                                   UnitCode = db.RetailUnits.Where(u =>
                                       u.Id == product.UnitId && u.BusinessId == businessId)
                                       .Select(u => u.Code).FirstOrDefault(),
                                   product.IsActive,
                                   product.ReorderLevel,
                                   Quantity = balance == null ? 0m : balance.Quantity,
                                   HasStockRecord = balance != null,
                                   InventoryValue = balance == null ? (decimal?)null : balance.InventoryValue
                               }).ToListAsync(cancellationToken);

            return Results.Ok(new { items, total, page = currentPage, pageSize = PageSize });
        });

        group.MapGet("/locations/{locationId:long}/movements", async (long businessId,
            long locationId, long? productId, int? page, ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken) =>
        {
            var denied = await CheckLocation(db, user, businessId, locationId, false, cancellationToken);
            if (denied is not null) return denied;
            var currentPage = page ?? 1;
            if (currentPage is < 1 or > 100000 || productId is <= 0)
                return Results.BadRequest(new { message = "Invalid page or product." });

            var query = from movement in db.RetailStockMovements.AsNoTracking()
                        join product in db.RetailProducts.AsNoTracking()
                            on movement.ProductId equals product.Id
                        join actor in db.Users.AsNoTracking()
                            on movement.ActorUserId equals actor.Id
                        where movement.BusinessId == businessId &&
                              movement.LocationId == locationId &&
                              product.BusinessId == businessId
                        select new
                        {
                            movement.Id,
                            movement.ProductId,
                            product.Name,
                            product.Sku,
                            UnitCode = db.RetailUnits.Where(u =>
                                u.Id == product.UnitId && u.BusinessId == businessId)
                                .Select(u => u.Code).FirstOrDefault(),
                            movement.QuantityChange,
                            movement.BalanceAfter,
                            movement.SourceType,
                            movement.SourceId,
                            movement.Reason,
                            movement.OpeningUnitCost,
                            movement.MovementValue,
                            movement.PostedAtUtc,
                            Actor = actor.Email
                        };
            if (productId is > 0) query = query.Where(x => x.ProductId == productId);

            var total = await query.CountAsync(cancellationToken);
            var items = await query.OrderByDescending(x => x.Id)
                .Skip((currentPage - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
            return Results.Ok(new { items, total, page = currentPage, pageSize = PageSize });
        });

        group.MapGet("/locations/{locationId:long}/reconciliation/{productId:long}", async (
            long businessId, long locationId, long productId, ClaimsPrincipal user,
            AppDbContext db, CancellationToken cancellationToken) =>
        {
            var denied = await CheckLocation(db, user, businessId, locationId, false, cancellationToken);
            if (denied is not null) return denied;
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);
            try
            {
                if (!await db.RetailProducts.AsNoTracking().AnyAsync(x =>
                    x.BusinessId == businessId && x.Id == productId, cancellationToken))
                    return Results.NotFound();
                var balance = await db.RetailStockBalances.AsNoTracking().Where(x =>
                    x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == productId)
                    .Select(x => new { x.Quantity, x.InventoryValue }).SingleOrDefaultAsync(cancellationToken);
                var movements = db.RetailStockMovements.AsNoTracking().Where(x =>
                    x.BusinessId == businessId && x.LocationId == locationId && x.ProductId == productId);
                var ledger = await movements.GroupBy(x => x.ProductId).Select(g => new
                {
                    Count = g.Count(), Quantity = g.Sum(x => x.QuantityChange),
                    Value = g.Sum(x => x.MovementValue ?? 0m),
                    Unknown = g.Count(x => x.MovementValue == null && x.QuantityChange != 0m)
                }).SingleOrDefaultAsync(cancellationToken);
                var latest = await movements.OrderByDescending(x => x.Id)
                    .Select(x => (decimal?)x.BalanceAfter).FirstOrDefaultAsync(cancellationToken);
                var ledgerQuantity = ledger?.Quantity ?? 0m;
                var difference = (balance?.Quantity ?? 0m) - ledgerQuantity;
                var status = balance is null && ledger is null ? "NotInitialized" :
                    balance is not null && ledger is not null && difference == 0m && balance.Quantity == latest
                        ? "Matched" : "Mismatch";
                decimal? ledgerValue = ledger is not null && ledger.Unknown == 0 ? ledger.Value : null;
                // An exhausted stock balance resets cost to zero. Earlier unknown costs must
                // not make later, fully valued stock unverifiable forever.
                if (ledger is not null && ledger.Unknown > 0 && status == "Matched")
                {
                    var resetId = await movements.Where(x => x.BalanceAfter == 0m)
                        .OrderByDescending(x => x.Id).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
                    if (resetId.HasValue)
                    {
                        var afterReset = await movements.Where(x => x.Id > resetId.Value)
                            .GroupBy(x => x.ProductId).Select(g => new
                            {
                                Value = g.Sum(x => x.MovementValue ?? 0m),
                                Unknown = g.Count(x => x.MovementValue == null && x.QuantityChange != 0m)
                            }).SingleOrDefaultAsync(cancellationToken);
                        if (afterReset is null || afterReset.Unknown == 0)
                            ledgerValue = afterReset?.Value ?? 0m;
                    }
                }
                var valueDifference = balance?.InventoryValue - ledgerValue;
                var valueStatus = status == "NotInitialized" ? "NotInitialized" :
                    status != "Matched" ? "Unverified" :
                    ledgerValue is null ? "Unknown" :
                    balance?.InventoryValue is null || valueDifference != 0m ? "Mismatch" : "Matched";
                await transaction.CommitAsync(cancellationToken);
                return Results.Ok(new
                {
                    productId, locationId, status, recordedQuantity = balance?.Quantity,
                    ledgerQuantity, latestBalance = latest, difference, movementCount = ledger?.Count ?? 0,
                    valueStatus, recordedValue = balance?.InventoryValue, ledgerValue, valueDifference
                });
            }
            catch (Exception error) when (StockPosting.IsSqlConflict(error))
            {
                return Results.Conflict(new { message = "Stock is changing. Check reconciliation again." });
            }
        });

        group.MapPost("/locations/{locationId:long}/opening", async (long businessId,
            long locationId, OpeningStockRequest request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
            await PostOpening(db, user, businessId, locationId, [request], false, ct));

        group.MapPost("/locations/{locationId:long}/opening/bulk", async (long businessId,
            long locationId, BulkOpeningRequest request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
            await PostOpening(db, user, businessId, locationId, request.Items, true, ct));
    }

    private static decimal? OpeningValue(RetailStockMovement movement) => movement.OpeningUnitCost.HasValue
        ? decimal.Round(movement.QuantityChange * movement.OpeningUnitCost.Value, 2, MidpointRounding.AwayFromZero) : null;

    private static async Task<IResult> PostOpening(AppDbContext db, ClaimsPrincipal user, long businessId,
        long locationId, OpeningStockRequest?[]? requests, bool bulk, CancellationToken ct)
    {
        var denied = await CheckLocation(db, user, businessId, locationId, true, ct);
        if (denied is not null) return denied;
        if (requests is null || requests.Length is < 1 or > 50 ||
            requests.Any(x => x is null || x.ProductId <= 0 || x.Quantity is < 0 or > 9999999999.999m ||
                decimal.Round(x.Quantity, 3) != x.Quantity ||
                (bulk && x.OpeningUnitCost is null) ||
                (x.OpeningUnitCost.HasValue && (x.OpeningUnitCost.Value is < 0 or > 9999999999.99m ||
                    decimal.Round(x.OpeningUnitCost.Value, 2) != x.OpeningUnitCost.Value ||
                    decimal.Round(x.Quantity * x.OpeningUnitCost.Value, 2, MidpointRounding.AwayFromZero) > 9999999999.99m))) ||
            requests.Select(x => x!.ProductId).Distinct().Count() != requests.Length)
            return Results.BadRequest(new { message = "Select 1–50 distinct products. Enter valid quantities and opening unit costs; maximum value per line is 9999999999.99." });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var rows = requests.Select(x => x!).OrderBy(x => x.ProductId).ToArray();
            var ids = rows.Select(x => x.ProductId).ToArray();
            var activeProducts = await db.RetailProducts.AsNoTracking().Where(x => x.BusinessId == businessId &&
                x.IsActive && ids.Contains(x.Id)).Select(x => new { x.Id, x.InventoryMode }).ToListAsync(ct);
            if (activeProducts.Count != ids.Length) return Results.NotFound();
            if (activeProducts.Any(x => x.InventoryMode != "StockManaged"))
                return Results.Conflict(new { code = "STOCK_MANAGEMENT_REQUIRED",
                    message = "Opening stock requires stock-managed products. No rows were posted." });
            var initialized = await db.RetailStockBalances.AsNoTracking().Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && ids.Contains(x.ProductId)).Select(x => x.ProductId).ToListAsync(ct);
            var previous = await db.RetailStockMovements.AsNoTracking().Where(x => x.BusinessId == businessId &&
                x.LocationId == locationId && ids.Contains(x.ProductId) && x.SourceType == "Opening").ToDictionaryAsync(x => x.ProductId, ct);
            var actor = long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var saved = new List<RetailStockMovement>(rows.Length);
            var created = 0;
            foreach (var row in rows)
            {
                if (initialized.Contains(row.ProductId) || previous.ContainsKey(row.ProductId))
                {
                    // A replay confirms the original opening, not the current stock balance.
                    if (bulk && initialized.Contains(row.ProductId) && previous.TryGetValue(row.ProductId, out var existing) &&
                        existing.QuantityChange == row.Quantity && existing.OpeningUnitCost == row.OpeningUnitCost)
                    {
                        saved.Add(existing);
                        continue;
                    }
                    return Results.Conflict(new { productId = row.ProductId, message = "Stock already initialized. Review its history; no new rows in this batch were posted." });
                }
                db.RetailStockBalances.Add(new RetailStockBalance
                {
                    BusinessId = businessId, LocationId = locationId, ProductId = row.ProductId, Quantity = row.Quantity,
                    InventoryValue = row.Quantity == 0 ? 0m : row.OpeningUnitCost.HasValue ? StockPosting.RoundValue(row.Quantity * row.OpeningUnitCost.Value) : null
                });
                var movement = new RetailStockMovement
                {
                    BusinessId = businessId, LocationId = locationId, ProductId = row.ProductId, ActorUserId = actor,
                    SourceType = "Opening", QuantityChange = row.Quantity, BalanceAfter = row.Quantity, OpeningUnitCost = row.OpeningUnitCost,
                    MovementValue = row.OpeningUnitCost.HasValue ? StockPosting.RoundValue(row.Quantity * row.OpeningUnitCost.Value) : null
                };
                db.RetailStockMovements.Add(movement);
                saved.Add(movement);
                created++;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            var items = saved.Select(m => new { m.Id, m.ProductId, m.QuantityChange, m.BalanceAfter,
                m.OpeningUnitCost, openingValue = OpeningValue(m) }).ToArray();
            if (bulk) return Results.Ok(new { items, created, retained = items.Length - created,
                totalOpeningValue = items.Sum(x => x.openingValue) });
            return Results.Created($"/api/businesses/{businessId}/stock/locations/{locationId}/movements?productId={items[0].ProductId}", items[0]);
        }
        catch (DbUpdateException ex) when (RetailModule.IsDuplicateKey(ex) || ex.InnerException is DbException { ErrorCode: 19 })
        {
            return Results.Conflict(new { message = "Opening stock already posted. Review and retry." });
        }
        catch (Exception ex) when (StockPosting.IsSqlConflict(ex))
        {
            return Results.Conflict(new { message = "Product or stock is being updated. Refresh and retry." });
        }
    }

    internal static Task<IResult?> CheckLocation(AppDbContext db,
        ClaimsPrincipal user, long businessId, long locationId, bool write, CancellationToken cancellationToken = default) =>
        RetailMasterEndpoints.CheckAccess(db, user, businessId, write, cancellationToken, locationId);

    private sealed record OpeningStockRequest(long ProductId, decimal Quantity, decimal? OpeningUnitCost = null);
    private sealed record BulkOpeningRequest(OpeningStockRequest?[]? Items);
}
