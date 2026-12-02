using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202140000_StockTransferCreationIntent")]
public sealed class StockTransferCreationIntent : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>("CreationIntent", "RetailStockTransfers",
            type: "nvarchar(8)", maxLength: 8, nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve transfer request identity; use a reviewed forward correction.");
}
