using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202120000_UntrackedUnitCost")]
public sealed class UntrackedUnitCost : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "RetailProducts", "RetailCashSaleLine" })
        {
            migrationBuilder.AddColumn<decimal>("UntrackedUnitCost", table,
                type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
            migrationBuilder.AddCheckConstraint($"CK_{table}_UntrackedUnitCost", table,
                "[UntrackedUnitCost] IS NULL OR ([InventoryMode] = 'Untracked' AND [UntrackedUnitCost] >= 0 AND [UntrackedUnitCost] <= 9999999999.99)");
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve posted cost history; use a reviewed forward correction or verified backup recovery.");
}
