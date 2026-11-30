using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessSaas.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RetailPricingPolicyAndAdjustmentCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CostEvidence",
                table: "RetailStockAdjustments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PostedUnitCost",
                table: "RetailStockAdjustments",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowProductPriceEditing",
                table: "Businesses",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DiscountType",
                table: "Businesses",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "FixedAmount");

            migrationBuilder.AddColumn<bool>(
                name: "EnableDiscount",
                table: "Businesses",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "MaximumDiscountLimit",
                table: "Businesses",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "PreventSellingBelowCost",
                table: "Businesses",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CostEvidence",
                table: "RetailStockAdjustments");

            migrationBuilder.DropColumn(
                name: "PostedUnitCost",
                table: "RetailStockAdjustments");

            migrationBuilder.DropColumn(
                name: "AllowProductPriceEditing",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "DiscountType",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "EnableDiscount",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "MaximumDiscountLimit",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "PreventSellingBelowCost",
                table: "Businesses");
        }
    }
}
