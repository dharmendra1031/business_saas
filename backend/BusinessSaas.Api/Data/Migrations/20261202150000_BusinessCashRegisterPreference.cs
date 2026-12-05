using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202150000_BusinessCashRegisterPreference")]
public sealed class BusinessCashRegisterPreference : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<bool>("CashRegisterEnabled", "Businesses",
            type: "bit", nullable: false, defaultValue: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve business register preferences and transaction history; use a reviewed forward correction.");
}
