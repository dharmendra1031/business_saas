using BusinessSaas.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261201130000_AddCashSubscriptionPayments")]
public sealed class AddCashSubscriptionPayments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_SubscriptionPayments_ProviderPaymentId", "SubscriptionPayments");
        migrationBuilder.AlterColumn<string>("ProviderPaymentId", "SubscriptionPayments",
            type: "nvarchar(80)", maxLength: 80, nullable: true,
            oldClrType: typeof(string), oldType: "nvarchar(80)", oldMaxLength: 80);
        migrationBuilder.AlterColumn<string>("ProviderOrderId", "SubscriptionPayments",
            type: "nvarchar(80)", maxLength: 80, nullable: true,
            oldClrType: typeof(string), oldType: "nvarchar(80)", oldMaxLength: 80);
        migrationBuilder.AddColumn<string>("PaymentMethod", "SubscriptionPayments",
            type: "nvarchar(16)", maxLength: 16, nullable: false, defaultValue: "Razorpay");
        migrationBuilder.AddColumn<string>("CashReceiptReference", "SubscriptionPayments",
            type: "nvarchar(80)", maxLength: 80, nullable: true);
        migrationBuilder.CreateIndex("IX_SubscriptionPayments_ProviderPaymentId", "SubscriptionPayments",
            "ProviderPaymentId", unique: true, filter: "[ProviderPaymentId] IS NOT NULL");
        migrationBuilder.CreateIndex("IX_SubscriptionPayments_CashReceiptReference", "SubscriptionPayments",
            "CashReceiptReference", unique: true, filter: "[CashReceiptReference] IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a verified pre-migration backup; cash receipts must not be discarded.");
}
