using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130090000_InventoryCostFoundation")]
public sealed class InventoryCostFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>("InventoryValue", "RetailStockBalances", type: "decimal(24,2)", precision: 24, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>("MovementValue", "RetailStockMovements", type: "decimal(24,2)", precision: 24, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>("AllocatedValue", "RetailStockTransferReceipts", type: "decimal(24,2)", precision: 24, scale: 2, nullable: true);
        // Only proven opening-only balances are backfilled; do not invent costs for historical movements.
        migrationBuilder.Sql("""
            UPDATE RetailStockMovements SET MovementValue = ROUND(QuantityChange * OpeningUnitCost, 2)
            WHERE SourceType = 'Opening' AND OpeningUnitCost IS NOT NULL;
            UPDATE b SET InventoryValue = m.MovementValue
            FROM RetailStockBalances b
            JOIN RetailStockMovements m ON m.BusinessId = b.BusinessId AND m.LocationId = b.LocationId AND m.ProductId = b.ProductId
            WHERE m.SourceType = 'Opening' AND m.MovementValue IS NOT NULL
              AND m.QuantityChange = b.Quantity AND m.BalanceAfter = b.Quantity
              AND NOT EXISTS (SELECT 1 FROM RetailStockMovements n WHERE n.BusinessId = b.BusinessId
                  AND n.LocationId = b.LocationId AND n.ProductId = b.ProductId AND n.Id <> m.Id);
            UPDATE RetailStockBalances SET InventoryValue = 0 WHERE Quantity = 0;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM RetailStockMovements WHERE MovementValue IS NOT NULL) OR EXISTS (SELECT 1 FROM RetailStockTransferReceipts WHERE AllocatedValue IS NOT NULL) OR EXISTS (SELECT 1 FROM RetailStockBalances WHERE InventoryValue IS NOT NULL AND InventoryValue <> 0) THROW 51000, 'Preserve inventory cost history before downgrade.', 1;");
        migrationBuilder.DropColumn("AllocatedValue", "RetailStockTransferReceipts");
        migrationBuilder.DropColumn("MovementValue", "RetailStockMovements");
        migrationBuilder.DropColumn("InventoryValue", "RetailStockBalances");
    }
}
