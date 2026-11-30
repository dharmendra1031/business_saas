using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessSaas.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RetailPostedPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                table: "RetailHeldBills",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "PricingRevision",
                table: "RetailHeldBills",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PricingPolicy",
                table: "RetailCashSales",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PricingRevision",
                table: "RetailCashSales",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AllocatedDiscount",
                table: "RetailCashSaleLine",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalUnitPrice",
                table: "RetailCashSaleLine",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                table: "RetailHeldBills");

            migrationBuilder.DropColumn(
                name: "PricingRevision",
                table: "RetailHeldBills");

            migrationBuilder.DropColumn(
                name: "PricingPolicy",
                table: "RetailCashSales");

            migrationBuilder.DropColumn(
                name: "PricingRevision",
                table: "RetailCashSales");

            migrationBuilder.DropColumn(
                name: "AllocatedDiscount",
                table: "RetailCashSaleLine");

            migrationBuilder.DropColumn(
                name: "OriginalUnitPrice",
                table: "RetailCashSaleLine");
        }
    }
}
