using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129210000_OpeningStockCost")]
public sealed class OpeningStockCost : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>("OpeningUnitCost", "RetailStockMovements",
            type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM RetailStockMovements WHERE OpeningUnitCost IS NOT NULL) THROW 51000, 'Preserve opening cost history before downgrading.', 1;");
        migrationBuilder.DropColumn("OpeningUnitCost", "RetailStockMovements");
    }
}
