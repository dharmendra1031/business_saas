using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203130000_PurchaseMixedUnits")]
public sealed class PurchaseMixedUnits : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_RetailPurchaseOrderLines_PurchaseOrderId_ProductId", "RetailPurchaseOrderLines");
        migrationBuilder.CreateIndex("IX_RetailPurchaseOrderLines_PurchaseOrderId_ProductId",
            "RetailPurchaseOrderLines", new[] { "PurchaseOrderId", "ProductId" }, unique: true,
            filter: "[SelectedUnitId] IS NULL");
        migrationBuilder.CreateIndex("IX_RetailPurchaseOrderLines_PurchaseOrderId_ProductId_SelectedUnitId",
            "RetailPurchaseOrderLines", new[] { "PurchaseOrderId", "ProductId", "SelectedUnitId" }, unique: true,
            filter: "[SelectedUnitId] IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve mixed-unit purchase history; use a reviewed forward correction.");
}
