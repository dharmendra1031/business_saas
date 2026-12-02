using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace BusinessSaas.Api.Features;

internal static class InventoryPolicy
{
    internal static Task<string> ReadDefault(AppDbContext db, long businessId, CancellationToken ct = default) =>
        db.Businesses.AsNoTracking().Where(x => x.Id == businessId)
            .Select(x => x.DefaultInventoryMode).SingleAsync(ct);

    // Do not release Untracked until every posting, pricing and reversal path understands it.
    internal static IResult? ValidateReleasedMode(string mode) => mode switch
    {
        "StockManaged" => null,
        "Untracked" => Results.Conflict(new { code = "INVENTORY_MODE_NOT_RELEASED",
            message = "Without Stock Management is not yet available." }),
        _ => Results.BadRequest(new { message = "Select a valid inventory mode." })
    };
}
