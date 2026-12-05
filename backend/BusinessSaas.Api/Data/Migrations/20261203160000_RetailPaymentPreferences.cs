using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203160000_RetailPaymentPreferences")]
public sealed class RetailPaymentPreferences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("UpiPaymentsEnabled", "Businesses", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<bool>("PartialPaymentsEnabled", "Businesses", nullable: false, defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve business payment preferences; use a reviewed forward correction.");
}
