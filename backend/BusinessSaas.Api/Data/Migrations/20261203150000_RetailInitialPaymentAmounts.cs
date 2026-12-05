using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203150000_RetailInitialPaymentAmounts")]
public sealed class RetailInitialPaymentAmounts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>("InitialCashAmount", "RetailCashSales", type: "decimal(18,2)", nullable: true);
        migrationBuilder.AddColumn<decimal>("InitialUpiAmount", "RetailCashSales", type: "decimal(18,2)", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve posted payment allocations; use a reviewed forward correction.");
}
