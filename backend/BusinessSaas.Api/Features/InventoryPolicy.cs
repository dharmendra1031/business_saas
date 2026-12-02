using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

internal static class InventoryPolicy
{
    internal const string CheckoutTestSetting = "RetailInventory:UntrackedCheckoutTestEnabled";

    internal static bool HasUntrackedLines(RetailCashSale sale) =>
        sale.Lines.Any(line => line.InventoryMode != "StockManaged");

    internal static IResult PendingWorkflow() => Results.Conflict(new {
        code = "INVENTORY_MODE_WORKFLOW_NOT_RELEASED",
        message = "This inventory mode is not yet available for this workflow."
    });

    internal static Task<string> ReadDefault(AppDbContext db, long businessId, CancellationToken ct = default) =>
        db.Businesses.AsNoTracking().Where(x => x.Id == businessId)
            .Select(x => x.DefaultInventoryMode).SingleAsync(ct);

    // Conservative first release: never reinterpret a product with document history.
    // Caller must hold a serializable transaction and have already checked tenant ownership.
    internal static async Task<bool> HasTransactionHistory(AppDbContext db, long businessId, long productId)
    {
        if (await db.RetailStockBalances.AsNoTracking().AnyAsync(x => x.BusinessId == businessId && x.ProductId == productId) ||
            await db.RetailStockMovements.AsNoTracking().AnyAsync(x => x.BusinessId == businessId && x.ProductId == productId) ||
            await db.RetailStockAdjustments.AsNoTracking().AnyAsync(x => x.BusinessId == businessId && x.ProductId == productId) ||
            await db.RetailPurchaseOrderLines.AsNoTracking().AnyAsync(x => x.ProductId == productId) ||
            await db.RetailStockTransferLines.AsNoTracking().AnyAsync(x => x.ProductId == productId) ||
            await db.Set<RetailCashSaleLine>().AsNoTracking().AnyAsync(x => x.ProductId == productId))
            return true;

        // Resumed drafts can still exist on a POS terminal. Cancelled drafts cannot post.
        var drafts = db.RetailHeldBills.AsNoTracking().Where(x => x.BusinessId == businessId && x.Status != "Cancelled")
            .Select(x => x.ItemsJson).AsAsyncEnumerable();
        await foreach (var json in drafts)
        {
            try
            {
                var items = System.Text.Json.JsonSerializer.Deserialize<List<RetailCashSales.Item>>(json,
                    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                if (items is null || items.Any(x => x is null || x.ProductId == productId)) return true;
            }
            catch (System.Text.Json.JsonException)
            {
                // Unreadable history must be reconciled rather than ignored.
                return true;
            }
        }
        return false;
    }

    // Do not release Untracked until every posting, pricing and reversal path understands it.
    internal static IResult? ValidateReleasedMode(string mode, bool isolatedAcceptance = false) => mode switch
    {
        "StockManaged" => null,
        "Untracked" when isolatedAcceptance => null,
        "Untracked" => Results.Conflict(new { code = "INVENTORY_MODE_NOT_RELEASED",
            message = "Without Stock Management is not yet available." }),
        _ => Results.BadRequest(new { message = "Select a valid inventory mode." })
    };
}
