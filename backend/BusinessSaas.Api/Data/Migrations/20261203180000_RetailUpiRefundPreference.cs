using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203180000_RetailUpiRefundPreference")]
public sealed class RetailUpiRefundPreference : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<bool>("UpiRefundEnabled", "Businesses", nullable: false, defaultValue: false);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve refund preferences; use a reviewed forward correction.");
}
