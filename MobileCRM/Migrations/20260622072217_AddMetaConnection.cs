using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddMetaConnection : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Persons",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(256)",
                oldMaxLength: 256);

            migrationBuilder.CreateTable(
                name: "MetaPageConnections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    PageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PageName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PageAccessTokenCiphertext = table.Column<string>(type: "text", nullable: false),
                    AppSecretCiphertext = table.Column<string>(type: "text", nullable: false),
                    WebhookVerifyToken = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RrCursor = table.Column<int>(type: "integer", nullable: false),
                    LastSyncAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetaPageConnections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MetaPageConnections_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MetaConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    MetaPageConnectionId = table.Column<int>(type: "integer", nullable: false),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    OpportunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    SenderPsid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SenderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LastMessageAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastMessagePreview = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UnreadCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetaConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MetaConversations_MetaPageConnections_MetaPageConnectionId",
                        column: x => x.MetaPageConnectionId,
                        principalTable: "MetaPageConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MetaConversations_Opportunities_OpportunityId",
                        column: x => x.OpportunityId,
                        principalTable: "Opportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_MetaConversations_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MetaConversations_Persons_PersonId",
                        column: x => x.PersonId,
                        principalTable: "Persons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "MetaMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    MetaMessageId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    AttachmentsJson = table.Column<string>(type: "text", nullable: true),
                    SentAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetaMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MetaMessages_MetaConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "MetaConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MetaConversations_MetaPageConnectionId_SenderPsid",
                table: "MetaConversations",
                columns: new[] { "MetaPageConnectionId", "SenderPsid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MetaConversations_OpportunityId",
                table: "MetaConversations",
                column: "OpportunityId");

            migrationBuilder.CreateIndex(
                name: "IX_MetaConversations_OrganizationId_LastMessageAtUtc",
                table: "MetaConversations",
                columns: new[] { "OrganizationId", "LastMessageAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MetaConversations_PersonId",
                table: "MetaConversations",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_MetaMessages_ConversationId_SentAtUtc",
                table: "MetaMessages",
                columns: new[] { "ConversationId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MetaMessages_MetaMessageId",
                table: "MetaMessages",
                column: "MetaMessageId",
                unique: true,
                filter: "\"MetaMessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MetaPageConnections_OrganizationId",
                table: "MetaPageConnections",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MetaPageConnections_PageId",
                table: "MetaPageConnections",
                column: "PageId",
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MetaMessages");

            migrationBuilder.DropTable(
                name: "MetaConversations");

            migrationBuilder.DropTable(
                name: "MetaPageConnections");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Persons",
                type: "character varying(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(256)",
                oldMaxLength: 256,
                oldNullable: true);
        }
    }
}
