using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddPersonFacebookId : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FacebookId",
                table: "Persons",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Persons_OrganizationId_FacebookId",
                table: "Persons",
                columns: new[] { "OrganizationId", "FacebookId" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Persons_OrganizationId_FacebookId",
                table: "Persons");

            migrationBuilder.DropColumn(
                name: "FacebookId",
                table: "Persons");
        }
    }
}
