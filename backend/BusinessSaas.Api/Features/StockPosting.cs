using BusinessSaas.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

public static class StockPosting
{
    private const decimal MaxQuantity = 9999999999.999m;
    internal const decimal MaxValue = 9999999999999999999999.99m;

    public static bool ValidBaseQuantity(decimal quantity, decimal factor)
    {
        if (quantity is <= 0 or > MaxQuantity || factor is < 0.001m or > 9999999.999m ||
            decimal.Round(quantity, 3) != quantity || decimal.Round(factor, 3) != factor)
            return false;
        var converted = quantity * factor;
        return converted is > 0 and <= MaxQuantity && decimal.Round(converted, 3) == converted;
    }

    public static bool IsSqlConflict(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
            if (cause is SqlException { Number: 1205 or 1222 or 3960 or 2601 or 2627 })
                return true;
        return false;
    }

    public static decimal RoundValue(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    // Calculate cumulative allocations so the last partial receipt absorbs rounding exactly.
    public static decimal Allocate(decimal value, decimal totalQuantity, decimal quantity) =>
        quantity == totalQuantity ? value : RoundValue(value * (quantity / totalQuantity));

    // The caller owns the transaction, so the business document and stock post commit together.
    // A failed update leaves the balance and ledger untouched.
    public static async Task<decimal?> ApplyAsync(AppDbContext db, long businessId,
        long locationId, long productId, decimal change, string sourceType,
        long sourceId, long actorUserId, decimal? expectedQuantity = null,
        string? reason = null, decimal? incomingValue = null)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Stock posting requires a database transaction.");

        if (businessId <= 0 || locationId <= 0 || productId <= 0 ||
            sourceId <= 0 || actorUserId <= 0 ||
            string.IsNullOrWhiteSpace(sourceType) || sourceType.Length > 30 ||
            change == 0 || change is < -MaxQuantity or > MaxQuantity ||
            decimal.Round(change, 3) != change)
            throw new ArgumentException("Invalid stock movement.");

        if (await db.RetailStockMovements.AsNoTracking().AnyAsync(x =>
                x.BusinessId == businessId && x.SourceType == sourceType &&
                x.SourceId == sourceId))
            return null;

        // Protect every stock writer, including direct calls from receiving, transfers and returns.
        // Product policy transitions remain disabled until historical and pending documents are safe.
        if (!await db.RetailProducts.AsNoTracking().AnyAsync(x =>
                x.BusinessId == businessId && x.Id == productId && x.InventoryMode == "StockManaged"))
            return null;

        var balances = db.RetailStockBalances.Where(x => x.BusinessId == businessId &&
            x.LocationId == locationId && x.ProductId == productId);
        var before = await balances.AsNoTracking().SingleOrDefaultAsync();
        var oldQuantity = before?.Quantity ?? 0m;
        if (expectedQuantity.HasValue && (before is null || oldQuantity != expectedQuantity.Value)) return null;
        var balanceAfter = oldQuantity + change;
        if (balanceAfter is < 0 or > MaxQuantity) return null;
        var oldValue = oldQuantity == 0 ? 0m : before?.InventoryValue;
        decimal? movementValue = change < 0
            ? oldValue.HasValue ? -Allocate(oldValue.Value, oldQuantity, -change) : null
            : incomingValue.HasValue ? RoundValue(incomingValue.Value) : null;
        decimal? valueAfter = balanceAfter == 0 ? 0m :
            oldValue.HasValue && movementValue.HasValue ? oldValue.Value + movementValue.Value : null;
        if (movementValue is < -MaxValue or > MaxValue || valueAfter is < 0 or > MaxValue ||
            (change > 0 && incomingValue is < 0)) return null;

        if (before is null)
        {
            if (change < 0 || expectedQuantity.HasValue) return null;
            db.RetailStockBalances.Add(new RetailStockBalance
            {
                BusinessId = businessId, LocationId = locationId, ProductId = productId,
                Quantity = balanceAfter, InventoryValue = valueAfter
            });
            await db.SaveChangesAsync();
        }
        else
        {
            // Compare quantity AND value: concurrent sales/receiving cannot overwrite either.
            var updated = await balances.Where(x => x.Id == before.Id && x.Quantity == oldQuantity &&
                x.InventoryValue == before.InventoryValue)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Quantity, balanceAfter)
                    .SetProperty(x => x.InventoryValue, valueAfter));
            if (updated != 1) return null;
        }

        db.RetailStockMovements.Add(new RetailStockMovement
        {
            BusinessId = businessId,
            LocationId = locationId,
            ProductId = productId,
            ActorUserId = actorUserId,
            SourceType = sourceType,
            SourceId = sourceId,
            Reason = reason,
            QuantityChange = change,
            BalanceAfter = balanceAfter,
            MovementValue = movementValue,
            PostedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return balanceAfter;
    }
}
