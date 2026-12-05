using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261201100000_BusinessTypeCatalogue")]
public sealed class BusinessTypeCatalogue : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Existing Retail row and release policy are deliberately untouched.
        migrationBuilder.InsertData(
            table: "BusinessTypes",
            columns: new[] { "Id", "Code", "Name", "IsSupported", "ReleaseState", "ReleaseRevision" },
            columnTypes: new[] { "bigint", "nvarchar(40)", "nvarchar(100)", "bit", "nvarchar(24)", "int" },
            values: new object[,]
            {
                { 2L, "RESTAURANT", "Food & Restaurant", false, "Coming Soon", 0 },
                { 3L, "SALON", "Salon & Spa", false, "Coming Soon", 0 },
                { 4L, "WHOLESALE", "Wholesale & Distribution", false, "Coming Soon", 0 },
                { 5L, "MANUFACTURING", "Manufacturing", false, "Coming Soon", 0 },
                { 6L, "REPAIR", "Service & Repair", false, "Coming Soon", 0 },
                { 7L, "HEALTHCARE", "Healthcare", false, "Coming Soon", 0 },
                { 8L, "CONSTRUCTION", "Construction", false, "Coming Soon", 0 },
                { 9L, "HOSPITALITY", "Hotel & Hospitality", false, "Coming Soon", 0 },
                { 10L, "EDUCATION", "Education", false, "Coming Soon", 0 },
                { 11L, "RENTAL", "Rental Business", false, "Coming Soon", 0 },
                { 12L, "FITNESS", "Fitness & Wellness", false, "Coming Soon", 0 },
                { 13L, "PROFESSIONAL_SERVICES", "Professional Services", false, "Coming Soon", 0 },
                { 14L, "LAUNDRY", "Laundry & Dry Cleaning", false, "Coming Soon", 0 },
                { 15L, "TAILORING", "Tailoring & Boutique", false, "Coming Soon", 0 }
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Restore a verified pre-upgrade backup instead of deleting business type records or their release policies.");
}
