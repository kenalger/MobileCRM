using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddMetaAutoReply : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AutoReplyConfirmedAtUtc",
                table: "MetaConversations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AutoReplyDisabledAtUtc",
                table: "MetaConversations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AutoReplyLastInboundMid",
                table: "MetaConversations",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AutoReplyPromptedAtUtc",
                table: "MetaConversations",
                type: "timestamp with time zone",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutoReplyConfirmedAtUtc",
                table: "MetaConversations");

            migrationBuilder.DropColumn(
                name: "AutoReplyDisabledAtUtc",
                table: "MetaConversations");

            migrationBuilder.DropColumn(
                name: "AutoReplyLastInboundMid",
                table: "MetaConversations");

            migrationBuilder.DropColumn(
                name: "AutoReplyPromptedAtUtc",
                table: "MetaConversations");
        }
    }
}
