using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddOpportunityIsReleased : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsReleased",
                table: "Opportunities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_OrganizationId_IsReleased",
                table: "Opportunities",
                columns: new[] { "OrganizationId", "IsReleased" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Opportunities_OrganizationId_IsReleased",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "IsReleased",
                table: "Opportunities");
        }
    }
}
