using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203140000_RetailRefundPreferences")]
public sealed class RetailRefundPreferences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("ReturnsEnabled", "Businesses", nullable: false, defaultValue: true);
        migrationBuilder.AddColumn<bool>("CashRefundEnabled", "Businesses", nullable: false, defaultValue: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve refund settings; use a reviewed forward correction.");
}
