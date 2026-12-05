using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessSaas.Api.Data.Migrations;

public partial class AdminManagedAccounts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "IsActive", table: "AspNetUsers", type: "bit", nullable: false, defaultValue: true);
        migrationBuilder.DropTable("PlatformOwnerInvitations");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.InvalidOperationException("Restore a verified pre-upgrade backup instead of recreating deleted invitation data or dropping account status.");
}
