using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202130000_RenameFoodSnacksSubtype")]
public sealed class RenameFoodSnacksSubtype : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Rename the original default only; preserve administrator customizations,
        // the permanent subtype identity, parent, active status and tenant links.
        migrationBuilder.Sql("""
            UPDATE [BusinessSubtypes] SET [Name] = N'Food & Snacks Shop'
            WHERE [Id] = 101 AND [BusinessTypeId] = 2 AND [Code] = N'FOOD-01'
                AND [Name] = N'Samosa & Snacks Shop'
                AND NOT EXISTS (SELECT 1 FROM [BusinessSubtypes]
                    WHERE [BusinessTypeId] = 2 AND [Id] <> 101
                        AND UPPER([Name]) = UPPER(N'Food & Snacks Shop'));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve subtype customizations; use a reviewed forward correction or verified backup recovery.");
}
