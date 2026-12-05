using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203200000_RetailExchangeAllocations")]
public sealed class RetailExchangeAllocations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>("NetUpiSettlement", "RetailCashReturns", type: "decimal(18,2)", nullable: true);
        migrationBuilder.AddColumn<decimal>("ExchangeAppliedAmount", "RetailCashReturns", type: "decimal(18,2)", nullable: true);
        migrationBuilder.DropCheckConstraint("CK_RetailCashReturns_Allocation", "RetailCashReturns");
        migrationBuilder.AddCheckConstraint("CK_RetailCashReturns_Allocation", "RetailCashReturns",
            "([NetUpiSettlement] IS NULL AND [ExchangeAppliedAmount] IS NULL AND (([CashRefundAmount] IS NULL AND [UpiRefundAmount] IS NULL AND [CreditAdjustmentAmount] IS NULL) OR ([CashRefundAmount] IS NOT NULL AND [UpiRefundAmount] IS NOT NULL AND [CreditAdjustmentAmount] IS NOT NULL AND [ReplacementSaleId] IS NULL AND [CashRefundAmount] >= 0 AND [UpiRefundAmount] >= 0 AND [CreditAdjustmentAmount] >= 0 AND [CashRefundAmount] + [UpiRefundAmount] + [CreditAdjustmentAmount] = [Total] AND ([CashRefundAmount] > 0 OR [RegisterSessionId] IS NULL)))) OR ([NetUpiSettlement] IS NOT NULL AND [ExchangeAppliedAmount] IS NOT NULL AND [ReplacementSaleId] IS NOT NULL AND [NetCashSettlement] IS NOT NULL AND [CashRefundAmount] IS NOT NULL AND [UpiRefundAmount] IS NOT NULL AND [CreditAdjustmentAmount] IS NOT NULL AND [ExchangeAppliedAmount] >= 0 AND [CreditAdjustmentAmount] >= 0 AND [CashRefundAmount] >= 0 AND [UpiRefundAmount] >= 0 AND [CashRefundAmount] = CASE WHEN [NetCashSettlement] < 0 THEN -[NetCashSettlement] ELSE 0 END AND [UpiRefundAmount] = CASE WHEN [NetUpiSettlement] < 0 THEN -[NetUpiSettlement] ELSE 0 END AND (([NetCashSettlement] >= 0 AND [NetUpiSettlement] >= 0) OR ([NetCashSettlement] <= 0 AND [NetUpiSettlement] <= 0)) AND [ExchangeAppliedAmount] + [CreditAdjustmentAmount] + [CashRefundAmount] + [UpiRefundAmount] = [Total] AND ([NetCashSettlement] <> 0 OR [RegisterSessionId] IS NULL))");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve posted exchange allocations; use a reviewed forward correction.");
}
