using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129100000_RetailHeldBills")]
public sealed class RetailHeldBills : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("RetailHeldBills", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            BusinessId = table.Column<long>(type: "bigint", nullable: false),
            LocationId = table.Column<long>(type: "bigint", nullable: false),
            ActorUserId = table.Column<long>(type: "bigint", nullable: false),
            CustomerId = table.Column<long>(type: "bigint", nullable: true),
            RequestKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
            Status = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
            ItemsJson = table.Column<string>(type: "nvarchar(max)", maxLength: 40000, nullable: false),
            Total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
            CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
            ResolutionKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
            ResolvedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_RetailHeldBills", x => x.Id);
            table.ForeignKey("FK_RetailHeldBills_Businesses_BusinessId", x => x.BusinessId, "Businesses", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_RetailHeldBills_BusinessLocations_LocationId", x => x.LocationId, "BusinessLocations", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_RetailHeldBills_AspNetUsers_ActorUserId", x => x.ActorUserId, "AspNetUsers", "Id", onDelete: ReferentialAction.Restrict);
            table.ForeignKey("FK_RetailHeldBills_RetailCustomers_CustomerId", x => x.CustomerId, "RetailCustomers", "Id", onDelete: ReferentialAction.Restrict);
            table.CheckConstraint("CK_RetailHeldBills_State", "[Total] > 0 AND (([Status] = 'Held' AND [ResolutionKey] IS NULL AND [ResolvedAtUtc] IS NULL) OR ([Status] IN ('Resumed','Cancelled') AND [ResolutionKey] IS NOT NULL AND [ResolvedAtUtc] IS NOT NULL))");
        });
        migrationBuilder.CreateIndex("IX_RetailHeldBills_BusinessId_ActorUserId_RequestKey", "RetailHeldBills", new[] { "BusinessId", "ActorUserId", "RequestKey" }, unique: true);
        migrationBuilder.CreateIndex("IX_RetailHeldBills_BusinessId_ActorUserId_LocationId_Status_Id", "RetailHeldBills", new[] { "BusinessId", "ActorUserId", "LocationId", "Status", "Id" });
        migrationBuilder.CreateIndex("IX_RetailHeldBills_ActorUserId", "RetailHeldBills", "ActorUserId");
        migrationBuilder.CreateIndex("IX_RetailHeldBills_LocationId", "RetailHeldBills", "LocationId");
        migrationBuilder.CreateIndex("IX_RetailHeldBills_CustomerId", "RetailHeldBills", "CustomerId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM RetailHeldBills) THROW 51000, 'Saved held bills prevent downgrade.', 1;");
        migrationBuilder.DropTable("RetailHeldBills");
    }
}
