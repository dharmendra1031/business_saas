using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129110000_BusinessUserLocations")]
public sealed class BusinessUserLocations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("BusinessUserLocations", columns: table => new
        {
            BusinessUserId = table.Column<long>(type: "bigint", nullable: false),
            LocationId = table.Column<long>(type: "bigint", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_BusinessUserLocations", x => new { x.BusinessUserId, x.LocationId });
            table.ForeignKey("FK_BusinessUserLocations_BusinessUsers_BusinessUserId", x => x.BusinessUserId,
                "BusinessUsers", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_BusinessUserLocations_BusinessLocations_LocationId", x => x.LocationId,
                "BusinessLocations", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_BusinessUserLocations_LocationId", "BusinessUserLocations", "LocationId");
        migrationBuilder.Sql("""
            INSERT INTO BusinessUserLocations (BusinessUserId, LocationId)
            SELECT m.Id, l.Id FROM BusinessUsers m
            JOIN BusinessLocations l ON l.BusinessId = m.BusinessId
            WHERE m.RoleCode IN ('Manager', 'Cashier') AND l.IsPrimary = 1;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM BusinessUserLocations a JOIN BusinessLocations l ON l.Id = a.LocationId
                JOIN BusinessUsers m ON m.Id = a.BusinessUserId WHERE l.IsPrimary = 0 OR l.BusinessId <> m.BusinessId)
                OR EXISTS (SELECT 1 FROM BusinessUsers m JOIN BusinessLocations l ON l.BusinessId = m.BusinessId
                WHERE m.RoleCode IN ('Manager', 'Cashier') AND l.IsPrimary = 1
                AND NOT EXISTS (SELECT 1 FROM BusinessUserLocations a WHERE a.BusinessUserId = m.Id AND a.LocationId = l.Id))
            THROW 51000, 'Explicit branch assignments prevent downgrade.', 1;
            """);
        migrationBuilder.DropTable("BusinessUserLocations");
    }
}
