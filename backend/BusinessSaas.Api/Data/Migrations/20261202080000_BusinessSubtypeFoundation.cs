using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202080000_BusinessSubtypeFoundation")]
public sealed class BusinessSubtypeFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("BusinessSubtypes", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            BusinessTypeId = table.Column<long>(type: "bigint", nullable: false),
            Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
            Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
            IsActive = table.Column<bool>(type: "bit", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_BusinessSubtypes", x => x.Id);
            table.UniqueConstraint("AK_BusinessSubtypes_Id_BusinessTypeId", x => new { x.Id, x.BusinessTypeId });
            table.ForeignKey("FK_BusinessSubtypes_BusinessTypes_BusinessTypeId", x => x.BusinessTypeId,
                "BusinessTypes", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_BusinessSubtypes_BusinessTypeId_Code", "BusinessSubtypes",
            new[] { "BusinessTypeId", "Code" }, unique: true);
        migrationBuilder.InsertData(
            table: "BusinessSubtypes",
            columns: new[] { "Id", "BusinessTypeId", "Code", "Name", "IsActive" },
            columnTypes: new[] { "bigint", "bigint", "nvarchar(40)", "nvarchar(100)", "bit" },
            values: new object[,]
            {
                { 1L, 1L, "RET-01", "Kirana / Grocery Store", true },
                { 2L, 1L, "RET-02", "Supermarket", true },
                { 3L, 1L, "RET-03", "Departmental Store", true },
                { 4L, 1L, "RET-04", "Garments & Clothing", true },
                { 5L, 1L, "RET-05", "Footwear Shop", true },
                { 6L, 1L, "RET-06", "Electronics Shop", true },
                { 7L, 1L, "RET-07", "Mobile & Accessories", true },
                { 8L, 1L, "RET-08", "Hardware Shop", true },
                { 9L, 1L, "RET-09", "Electrical Shop", true },
                { 10L, 1L, "RET-10", "Cosmetics Shop", true },
                { 11L, 1L, "RET-11", "Stationery & Book Shop", true },
                { 12L, 1L, "RET-12", "Automobile Spare Parts", true },
                { 13L, 1L, "RET-13", "Furniture Shop", true },
                { 14L, 1L, "RET-14", "Jewellery Shop", true },
                { 15L, 1L, "RET-15", "Sports & Toys Shop", true },
                { 16L, 1L, "RET-16", "Gift Shop", true },
                { 17L, 1L, "RET-17", "Fruits & Vegetables", true },
                { 18L, 1L, "RET-18", "Dairy Shop", true },
                { 19L, 1L, "RET-19", "General Store", true },
                { 20L, 1L, "RET-20", "Other Retail Shop", true },
                { 101L, 2L, "FOOD-01", "Samosa & Snacks Shop", true },
                { 102L, 2L, "FOOD-02", "Sweet & Namkeen Shop", true },
                { 103L, 2L, "FOOD-03", "Bakery", true },
                { 104L, 2L, "FOOD-04", "Cafe", true },
                { 105L, 2L, "FOOD-05", "Restaurant", true },
                { 106L, 2L, "FOOD-06", "Food Stall", true }
            });

        // Existing tenants stay unclassified. No default is inferred from their name or products.
        migrationBuilder.AddColumn<long>("BusinessSubtypeId", "Businesses", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_Businesses_BusinessSubtypeId_BusinessTypeId", "Businesses",
            new[] { "BusinessSubtypeId", "BusinessTypeId" });
        migrationBuilder.AddForeignKey("FK_Businesses_BusinessSubtypes_BusinessSubtypeId_BusinessTypeId",
            "Businesses", new[] { "BusinessSubtypeId", "BusinessTypeId" }, "BusinessSubtypes",
            principalColumns: new[] { "Id", "BusinessTypeId" }, onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve subtype identities and assignments; use a reviewed forward correction or verified backup recovery.");
}
