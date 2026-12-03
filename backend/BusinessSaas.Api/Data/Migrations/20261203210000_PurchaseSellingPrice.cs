using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203210000_PurchaseSellingPrice")]
public sealed class PurchaseSellingPrice : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var column in new[] { "ExpectedSalePrice", "ProposedSalePrice" })
            migrationBuilder.AddColumn<decimal>(column, "RetailPurchaseOrderLines", type: "decimal(18,2)", nullable: true);
        foreach (var column in new[] { "PreviousSalePrice", "ResultingSalePrice" })
            migrationBuilder.AddColumn<decimal>(column, "RetailReceivingLines", type: "decimal(18,2)", nullable: true);
        migrationBuilder.AddColumn<string>("SalePriceOutcome", "RetailReceivingLines", type: "nvarchar(24)", maxLength: 24, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve purchase selling price history; use a reviewed forward correction.");
}
