using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BusinessSaas.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202090000_CompleteBusinessSubtypeCatalogue")]
public sealed class CompleteBusinessSubtypeCatalogue : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Classification only: never update parent support flags or existing tenant assignments.
        migrationBuilder.InsertData(
            table: "BusinessSubtypes",
            columns: new[] { "Id", "BusinessTypeId", "Code", "Name", "IsActive" },
            columnTypes: new[] { "bigint", "bigint", "nvarchar(40)", "nvarchar(100)", "bit" },
            values: new object[,]
            {
                { 201L, 3L, "SAL-01", "Men's Salon", true },
                { 202L, 3L, "SAL-02", "Beauty Parlour", true },
                { 203L, 3L, "SAL-03", "Unisex Salon", true },
                { 204L, 3L, "SAL-04", "Spa", true },
                { 301L, 4L, "WHL-01", "FMCG Distributor", true },
                { 302L, 4L, "WHL-02", "Garments Wholesale", true },
                { 303L, 4L, "WHL-03", "Electronics Wholesale", true },
                { 304L, 4L, "WHL-04", "Hardware Distributor", true },
                { 401L, 5L, "MFG-01", "Food Manufacturing", true },
                { 402L, 5L, "MFG-02", "Garments Manufacturing", true },
                { 403L, 5L, "MFG-03", "Furniture Manufacturing", true },
                { 404L, 5L, "MFG-04", "Industrial Manufacturing", true },
                { 501L, 6L, "REP-01", "Mobile Repair", true },
                { 502L, 6L, "REP-02", "Computer Repair", true },
                { 503L, 6L, "REP-03", "Automobile Garage", true },
                { 601L, 7L, "HLT-01", "Clinic", true },
                { 602L, 7L, "HLT-02", "Pharmacy", true },
                { 603L, 7L, "HLT-03", "Diagnostic Centre", true },
                { 701L, 8L, "CON-01", "Civil Contractor", true },
                { 702L, 8L, "CON-02", "Builder", true },
                { 703L, 8L, "CON-03", "Interior Contractor", true },
                { 801L, 9L, "HOS-01", "Hotel", true },
                { 802L, 9L, "HOS-02", "Guest House", true },
                { 803L, 9L, "HOS-03", "Resort", true },
                { 804L, 9L, "HOS-04", "Hostel", true },
                { 901L, 10L, "EDU-01", "School", true },
                { 902L, 10L, "EDU-02", "Coaching Centre", true },
                { 903L, 10L, "EDU-03", "Training Institute", true },
                { 1001L, 11L, "RNT-01", "Vehicle Rental", true },
                { 1002L, 11L, "RNT-02", "Equipment Rental", true },
                { 1003L, 11L, "RNT-03", "Furniture Rental", true },
                { 1101L, 12L, "FIT-01", "Gym", true },
                { 1102L, 12L, "FIT-02", "Yoga Centre", true },
                { 1103L, 12L, "FIT-03", "Fitness Studio", true },
                { 1201L, 13L, "PRO-01", "IT Company", true },
                { 1202L, 13L, "PRO-02", "Consultancy", true },
                { 1203L, 13L, "PRO-03", "Accounting Firm", true },
                { 1301L, 14L, "LND-01", "Laundry Shop", true },
                { 1302L, 14L, "LND-02", "Dry Cleaning", true },
                { 1303L, 14L, "LND-03", "Commercial Laundry", true },
                { 1401L, 15L, "TLR-01", "Men's Tailor", true },
                { 1402L, 15L, "TLR-02", "Ladies Tailor", true },
                { 1403L, 15L, "TLR-03", "Boutique", true }
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Preserve subtype identities and assignments; use a reviewed forward correction or verified backup recovery.");
}
