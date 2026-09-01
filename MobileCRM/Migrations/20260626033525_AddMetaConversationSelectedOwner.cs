using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddMetaConversationSelectedOwner : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SelectedOwnerUserId",
                table: "MetaConversations",
                type: "integer",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SelectedOwnerUserId",
                table: "MetaConversations");
        }
    }
}
