using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203190000_RetailReturnAllocations")]
public sealed class RetailReturnAllocations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var column in new[] { "CashRefundAmount", "UpiRefundAmount", "CreditAdjustmentAmount" })
            migrationBuilder.AddColumn<decimal>(column, "RetailCashReturns", type: "decimal(18,2)", nullable: true);
        migrationBuilder.AddCheckConstraint("CK_RetailCashReturns_Allocation", "RetailCashReturns",
            "([CashRefundAmount] IS NULL AND [UpiRefundAmount] IS NULL AND [CreditAdjustmentAmount] IS NULL) OR ([CashRefundAmount] IS NOT NULL AND [UpiRefundAmount] IS NOT NULL AND [CreditAdjustmentAmount] IS NOT NULL AND [ReplacementSaleId] IS NULL AND [CashRefundAmount] >= 0 AND [UpiRefundAmount] >= 0 AND [CreditAdjustmentAmount] >= 0 AND [CashRefundAmount] + [UpiRefundAmount] + [CreditAdjustmentAmount] = [Total] AND ([CashRefundAmount] > 0 OR [RegisterSessionId] IS NULL))");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve posted refund allocations; use a reviewed forward correction.");
}
