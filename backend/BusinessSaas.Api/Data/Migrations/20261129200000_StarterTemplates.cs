using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129200000_StarterTemplates")]
public sealed class StarterTemplates : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("StarterTemplates", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
            NameKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
            IsActive = table.Column<bool>(type: "bit", nullable: false),
            Revision = table.Column<int>(type: "int", nullable: false)
        }, constraints: table => table.PrimaryKey("PK_StarterTemplates", x => x.Id));
        migrationBuilder.CreateIndex("IX_StarterTemplates_NameKey", "StarterTemplates", "NameKey", unique: true);

        migrationBuilder.CreateTable("StarterTemplateProducts", columns: table => new
        {
            StarterTemplateId = table.Column<long>(type: "bigint", nullable: false),
            GlobalProductId = table.Column<long>(type: "bigint", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_StarterTemplateProducts", x => new { x.StarterTemplateId, x.GlobalProductId });
            table.ForeignKey("FK_StarterTemplateProducts_StarterTemplates_StarterTemplateId", x => x.StarterTemplateId,
                "StarterTemplates", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_StarterTemplateProducts_GlobalProducts_GlobalProductId", x => x.GlobalProductId,
                "GlobalProducts", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_StarterTemplateProducts_GlobalProductId", "StarterTemplateProducts", "GlobalProductId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM StarterTemplates) THROW 51000, 'Export starter templates before downgrading.', 1;");
        migrationBuilder.DropTable("StarterTemplateProducts");
        migrationBuilder.DropTable("StarterTemplates");
    }
}
