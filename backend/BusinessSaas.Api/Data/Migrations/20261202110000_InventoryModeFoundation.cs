using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202110000_InventoryModeFoundation")]
public sealed class InventoryModeFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Existing products and posted sale lines were always stock-managed.
        migrationBuilder.AddColumn<string>("DefaultInventoryMode", "Businesses",
            type: "nvarchar(24)", maxLength: 24, nullable: false, defaultValue: "StockManaged");
        migrationBuilder.AddColumn<string>("InventoryMode", "RetailProducts",
            type: "nvarchar(24)", maxLength: 24, nullable: false, defaultValue: "StockManaged");
        migrationBuilder.AddColumn<string>("InventoryMode", "RetailCashSaleLine",
            type: "nvarchar(24)", maxLength: 24, nullable: false, defaultValue: "StockManaged");
        migrationBuilder.AddCheckConstraint("CK_Businesses_DefaultInventoryMode", "Businesses",
            "[DefaultInventoryMode] IN ('StockManaged', 'Untracked')");
        migrationBuilder.AddCheckConstraint("CK_RetailProducts_InventoryMode", "RetailProducts",
            "[InventoryMode] IN ('StockManaged', 'Untracked')");
        migrationBuilder.AddCheckConstraint("CK_RetailCashSaleLine_InventoryMode", "RetailCashSaleLine",
            "[InventoryMode] IN ('StockManaged', 'Untracked')");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve inventory policy history; use a reviewed forward correction or verified backup recovery.");
}
