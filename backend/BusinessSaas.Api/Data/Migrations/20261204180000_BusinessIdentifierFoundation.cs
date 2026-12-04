using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204180000_BusinessIdentifierFoundation")]
public sealed class BusinessIdentifierFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "AK_BusinessLocations_BusinessId_Id", table: "BusinessLocations",
            columns: new[] { "BusinessId", "Id" });
        migrationBuilder.CreateTable(
            name: "BusinessIdentifiers",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                BusinessId = table.Column<long>(type: "bigint", nullable: false),
                LocationId = table.Column<long>(type: "bigint", nullable: true),
                CountryCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                NormalizedNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                VerifiedByUserId = table.Column<long>(type: "bigint", nullable: false),
                VerifiedAtUtc = table.Column<System.DateTime>(type: "datetime2", nullable: false),
                VerificationReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BusinessIdentifiers", x => x.Id);
                table.ForeignKey("FK_BusinessIdentifiers_Businesses_BusinessId", x => x.BusinessId,
                    "Businesses", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_BusinessIdentifiers_BusinessLocations_BusinessId_LocationId",
                    x => new { x.BusinessId, x.LocationId }, "BusinessLocations",
                    new[] { "BusinessId", "Id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_BusinessIdentifiers_AspNetUsers_VerifiedByUserId", x => x.VerifiedByUserId,
                    "AspNetUsers", "Id", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_BusinessIdentifiers_Scope",
                    "[CountryCode] = 'IN' AND (([Kind] = 'FSSAI' AND [LocationId] IS NOT NULL) OR ([Kind] IN ('GSTIN','UDYAM') AND [LocationId] IS NULL))");
            });
        migrationBuilder.CreateIndex("IX_BusinessIdentifiers_CountryCode_Kind_NormalizedNumber",
            "BusinessIdentifiers", new[] { "CountryCode", "Kind", "NormalizedNumber" }, unique: true);
        migrationBuilder.CreateIndex("IX_BusinessIdentifiers_BusinessId_Kind",
            "BusinessIdentifiers", new[] { "BusinessId", "Kind" });
        migrationBuilder.CreateIndex("IX_BusinessIdentifiers_BusinessId_LocationId",
            "BusinessIdentifiers", new[] { "BusinessId", "LocationId" });
        migrationBuilder.CreateIndex("IX_BusinessIdentifiers_VerifiedByUserId",
            "BusinessIdentifiers", "VerifiedByUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve verified identity history; use a reviewed forward correction.");
}
