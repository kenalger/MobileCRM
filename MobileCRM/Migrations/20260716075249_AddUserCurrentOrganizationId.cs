using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddUserCurrentOrganizationId : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CurrentOrganizationId",
                table: "Users",
                type: "integer",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CurrentOrganizationId",
                table: "Users");
        }
    }
}
