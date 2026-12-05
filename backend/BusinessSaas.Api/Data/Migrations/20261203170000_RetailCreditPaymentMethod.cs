using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203170000_RetailCreditPaymentMethod")]
public sealed class RetailCreditPaymentMethod : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("Method", "RetailCreditPayments", type: "nvarchar(8)", maxLength: 8,
            nullable: false, defaultValue: "Cash");
        migrationBuilder.AddCheckConstraint("CK_RetailCreditPayment_Method", "RetailCreditPayments",
            "[Method] IN ('Cash', 'UPI') AND ([Method] = 'Cash' OR [RegisterSessionId] IS NULL)");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve payment methods; use a reviewed forward correction.");
}
