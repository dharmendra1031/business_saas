using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129130000_GlobalMasterFoundation")]
public sealed class GlobalMasterFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("GlobalCategories", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            ParentId = table.Column<long>(type: "bigint", nullable: true),
            Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
            NameKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
            IsActive = table.Column<bool>(type: "bit", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_GlobalCategories", x => x.Id);
            table.ForeignKey("FK_GlobalCategories_GlobalCategories_ParentId", x => x.ParentId, "GlobalCategories", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_GlobalCategories_NameKey", "GlobalCategories", "NameKey", unique: true, filter: "[ParentId] IS NULL");
        migrationBuilder.CreateIndex("IX_GlobalCategories_ParentId_NameKey", "GlobalCategories", new[] { "ParentId", "NameKey" }, unique: true, filter: "[ParentId] IS NOT NULL");
        migrationBuilder.AddColumn<long>("GlobalCategoryId", "GlobalProducts", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_GlobalProducts_GlobalCategoryId", "GlobalProducts", "GlobalCategoryId");
        migrationBuilder.AddForeignKey("FK_GlobalProducts_GlobalCategories_GlobalCategoryId", "GlobalProducts", "GlobalCategoryId", "GlobalCategories", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddColumn<long>("GlobalCategoryId", "RetailCategories", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_RetailCategories_GlobalCategoryId", "RetailCategories", "GlobalCategoryId");
        migrationBuilder.AddForeignKey("FK_RetailCategories_GlobalCategories_GlobalCategoryId", "RetailCategories", "GlobalCategoryId", "GlobalCategories", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.CreateIndex("IX_RetailCategories_BusinessId_GlobalCategoryId", "RetailCategories", new[] { "BusinessId", "GlobalCategoryId" }, unique: true, filter: "[GlobalCategoryId] IS NOT NULL");

        migrationBuilder.CreateTable("GlobalBrands", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
            NameKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
            IsActive = table.Column<bool>(type: "bit", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_GlobalBrands", x => x.Id);
        });
        migrationBuilder.CreateIndex("IX_GlobalBrands_NameKey", "GlobalBrands", "NameKey", unique: true);
        migrationBuilder.AddColumn<long>("GlobalBrandId", "GlobalProducts", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_GlobalProducts_GlobalBrandId", "GlobalProducts", "GlobalBrandId");
        migrationBuilder.AddForeignKey("FK_GlobalProducts_GlobalBrands_GlobalBrandId", "GlobalProducts", "GlobalBrandId", "GlobalBrands", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddColumn<long>("GlobalBrandId", "RetailBrands", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_RetailBrands_GlobalBrandId", "RetailBrands", "GlobalBrandId");
        migrationBuilder.AddForeignKey("FK_RetailBrands_GlobalBrands_GlobalBrandId", "RetailBrands", "GlobalBrandId", "GlobalBrands", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.CreateIndex("IX_RetailBrands_BusinessId_GlobalBrandId", "RetailBrands", new[] { "BusinessId", "GlobalBrandId" }, unique: true, filter: "[GlobalBrandId] IS NOT NULL");

        migrationBuilder.CreateTable("GlobalUnits", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            Code = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
            Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
            NameKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
            IsActive = table.Column<bool>(type: "bit", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_GlobalUnits", x => x.Id);
        });
        migrationBuilder.CreateIndex("IX_GlobalUnits_NameKey", "GlobalUnits", "NameKey", unique: true);
        migrationBuilder.CreateIndex("IX_GlobalUnits_Code", "GlobalUnits", "Code", unique: true);
        migrationBuilder.AddColumn<long>("GlobalUnitId", "GlobalProducts", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_GlobalProducts_GlobalUnitId", "GlobalProducts", "GlobalUnitId");
        migrationBuilder.AddForeignKey("FK_GlobalProducts_GlobalUnits_GlobalUnitId", "GlobalProducts", "GlobalUnitId", "GlobalUnits", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddColumn<long>("GlobalUnitId", "RetailUnits", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex("IX_RetailUnits_GlobalUnitId", "RetailUnits", "GlobalUnitId");
        migrationBuilder.AddForeignKey("FK_RetailUnits_GlobalUnits_GlobalUnitId", "RetailUnits", "GlobalUnitId", "GlobalUnits", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        migrationBuilder.CreateIndex("IX_RetailUnits_BusinessId_GlobalUnitId", "RetailUnits", new[] { "BusinessId", "GlobalUnitId" }, unique: true, filter: "[GlobalUnitId] IS NOT NULL");

        migrationBuilder.DropIndex("IX_RetailCategories_BusinessId_NameKey", "RetailCategories");
        migrationBuilder.CreateIndex("IX_RetailCategories_BusinessId_NameKey", "RetailCategories", new[] { "BusinessId", "NameKey" }, unique: true, filter: "[ParentId] IS NULL");
        migrationBuilder.CreateIndex("IX_RetailCategories_BusinessId_ParentId_NameKey", "RetailCategories", new[] { "BusinessId", "ParentId", "NameKey" }, unique: true, filter: "[ParentId] IS NOT NULL");

        // Legacy categories are flat roots. Do not guess a hierarchy or merge products.
        // Leave invalid unit codes unmapped for explicit review; preserve every original value.
        migrationBuilder.Sql("""
            INSERT INTO GlobalCategories (Name, NameKey, IsActive)
            SELECT MIN(Category), UPPER(Category), 1 FROM GlobalProducts
            WHERE LEN(Category) >= 2 GROUP BY UPPER(Category);
            INSERT INTO GlobalBrands (Name, NameKey, IsActive)
            SELECT MIN(Brand), UPPER(Brand), 1 FROM GlobalProducts
            WHERE LEN(Brand) >= 2 GROUP BY UPPER(Brand);
            INSERT INTO GlobalUnits (Code, Name, NameKey, IsActive)
            SELECT Unit, CASE WHEN LEN(Unit)=1 THEN Unit + ' UNIT' ELSE Unit END,
                CASE WHEN LEN(Unit)=1 THEN Unit + ' UNIT' ELSE Unit END, 1
            FROM GlobalProducts WHERE LEN(Unit) BETWEEN 1 AND 12
                AND Unit COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9-]%'
            GROUP BY Unit;
            UPDATE p SET GlobalCategoryId = c.Id FROM GlobalProducts p
                JOIN GlobalCategories c ON c.NameKey = UPPER(p.Category) AND c.ParentId IS NULL;
            UPDATE p SET GlobalBrandId = b.Id FROM GlobalProducts p
                JOIN GlobalBrands b ON b.NameKey = UPPER(p.Brand);
            UPDATE p SET GlobalUnitId = u.Id FROM GlobalProducts p
                JOIN GlobalUnits u ON u.Code = p.Unit;

            -- Map existing adopted products' local masters only on exact identity matches.
            UPDATE c SET GlobalCategoryId = gc.Id FROM RetailCategories c
                JOIN RetailProducts rp ON rp.BusinessId = c.BusinessId AND rp.CategoryId = c.Id
                JOIN GlobalProducts gp ON gp.Id = rp.GlobalProductId
                JOIN GlobalCategories gc ON gc.Id = gp.GlobalCategoryId AND gc.ParentId IS NULL
                WHERE c.ParentId IS NULL AND c.NameKey = gc.NameKey;
            UPDATE b SET GlobalBrandId = gb.Id FROM RetailBrands b
                JOIN RetailProducts rp ON rp.BusinessId = b.BusinessId AND rp.BrandId = b.Id
                JOIN GlobalProducts gp ON gp.Id = rp.GlobalProductId
                JOIN GlobalBrands gb ON gb.Id = gp.GlobalBrandId AND gb.NameKey = b.NameKey;
            UPDATE u SET GlobalUnitId = gu.Id FROM RetailUnits u
                JOIN RetailProducts rp ON rp.BusinessId = u.BusinessId AND rp.UnitId = u.Id
                JOIN GlobalProducts gp ON gp.Id = rp.GlobalProductId
                JOIN GlobalUnits gu ON gu.Id = gp.GlobalUnitId AND gu.Code = u.Code;
            """);
        migrationBuilder.CreateIndex("IX_GlobalProducts_NameKey_GlobalBrandId_PackSizeKey_GlobalUnitId", "GlobalProducts",
            new[] { "NameKey", "GlobalBrandId", "PackSizeKey", "GlobalUnitId" }, unique: true,
            filter: "[Barcode] IS NULL AND [GlobalUnitId] IS NOT NULL AND [GlobalBrandId] IS NOT NULL");
        migrationBuilder.CreateIndex("IX_GlobalProducts_NameKey_PackSizeKey_GlobalUnitId", "GlobalProducts",
            new[] { "NameKey", "PackSizeKey", "GlobalUnitId" }, unique: true,
            filter: "[Barcode] IS NULL AND [GlobalUnitId] IS NOT NULL AND [GlobalBrandId] IS NULL AND [Brand] = ''");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Downgrade must never discard new hierarchy or ambiguous local classifications.
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM GlobalCategories WHERE ParentId IS NOT NULL)
                OR EXISTS (SELECT 1 FROM RetailCategories GROUP BY BusinessId, NameKey HAVING COUNT(*) > 1)
                OR EXISTS (SELECT 1 FROM RetailCategories WHERE GlobalCategoryId IS NOT NULL)
                OR EXISTS (SELECT 1 FROM RetailBrands WHERE GlobalBrandId IS NOT NULL)
                OR EXISTS (SELECT 1 FROM RetailUnits WHERE GlobalUnitId IS NOT NULL)
            THROW 51000, 'Global master mappings prevent a lossless downgrade.', 1;
            """);
        migrationBuilder.DropIndex("IX_GlobalProducts_NameKey_GlobalBrandId_PackSizeKey_GlobalUnitId", "GlobalProducts");
        migrationBuilder.DropIndex("IX_GlobalProducts_NameKey_PackSizeKey_GlobalUnitId", "GlobalProducts");
        migrationBuilder.DropIndex("IX_RetailCategories_BusinessId_ParentId_NameKey", "RetailCategories");
        migrationBuilder.DropIndex("IX_RetailCategories_BusinessId_NameKey", "RetailCategories");
        migrationBuilder.CreateIndex("IX_RetailCategories_BusinessId_NameKey", "RetailCategories", new[] { "BusinessId", "NameKey" }, unique: true);
        migrationBuilder.DropIndex("IX_RetailCategories_BusinessId_GlobalCategoryId", "RetailCategories");
        migrationBuilder.DropForeignKey("FK_GlobalProducts_GlobalCategories_GlobalCategoryId", "GlobalProducts");
        migrationBuilder.DropIndex("IX_GlobalProducts_GlobalCategoryId", "GlobalProducts");
        migrationBuilder.DropColumn("GlobalCategoryId", "GlobalProducts");
        migrationBuilder.DropForeignKey("FK_RetailCategories_GlobalCategories_GlobalCategoryId", "RetailCategories");
        migrationBuilder.DropIndex("IX_RetailCategories_GlobalCategoryId", "RetailCategories");
        migrationBuilder.DropColumn("GlobalCategoryId", "RetailCategories");
        migrationBuilder.DropTable("GlobalCategories");
        migrationBuilder.DropIndex("IX_RetailBrands_BusinessId_GlobalBrandId", "RetailBrands");
        migrationBuilder.DropForeignKey("FK_GlobalProducts_GlobalBrands_GlobalBrandId", "GlobalProducts");
        migrationBuilder.DropIndex("IX_GlobalProducts_GlobalBrandId", "GlobalProducts");
        migrationBuilder.DropColumn("GlobalBrandId", "GlobalProducts");
        migrationBuilder.DropForeignKey("FK_RetailBrands_GlobalBrands_GlobalBrandId", "RetailBrands");
        migrationBuilder.DropIndex("IX_RetailBrands_GlobalBrandId", "RetailBrands");
        migrationBuilder.DropColumn("GlobalBrandId", "RetailBrands");
        migrationBuilder.DropTable("GlobalBrands");
        migrationBuilder.DropIndex("IX_RetailUnits_BusinessId_GlobalUnitId", "RetailUnits");
        migrationBuilder.DropForeignKey("FK_GlobalProducts_GlobalUnits_GlobalUnitId", "GlobalProducts");
        migrationBuilder.DropIndex("IX_GlobalProducts_GlobalUnitId", "GlobalProducts");
        migrationBuilder.DropColumn("GlobalUnitId", "GlobalProducts");
        migrationBuilder.DropForeignKey("FK_RetailUnits_GlobalUnits_GlobalUnitId", "RetailUnits");
        migrationBuilder.DropIndex("IX_RetailUnits_GlobalUnitId", "RetailUnits");
        migrationBuilder.DropColumn("GlobalUnitId", "RetailUnits");
        migrationBuilder.DropTable("GlobalUnits");
    }
}
