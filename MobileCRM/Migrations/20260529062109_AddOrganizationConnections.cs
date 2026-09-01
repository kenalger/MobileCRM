using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddOrganizationConnections : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationConnections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    RemoteSystem = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RemoteOrgId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RemoteName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RemoteFunctionsUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    VerificationCodeHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    VerificationCodeExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OutboundKeyCiphertext = table.Column<string>(type: "text", nullable: true),
                    InboundKeyHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    InboundKeyLastFour = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false),
                    LastFailedAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LockedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ActivatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationConnections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationConnections_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConnectionEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizationConnectionId = table.Column<int>(type: "integer", nullable: false),
                    Direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    EventType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    StatusCode = table.Column<int>(type: "integer", nullable: true),
                    Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectionEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConnectionEvents_OrganizationConnections_OrganizationConnec~",
                        column: x => x.OrganizationConnectionId,
                        principalTable: "OrganizationConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConnectionEvents_OrganizationConnectionId_CreatedAtUtc",
                table: "ConnectionEvents",
                columns: new[] { "OrganizationConnectionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ConnectionEvents_OrganizationConnectionId_EventType",
                table: "ConnectionEvents",
                columns: new[] { "OrganizationConnectionId", "EventType" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationConnections_OrganizationId_RemoteSystem_RemoteO~",
                table: "OrganizationConnections",
                columns: new[] { "OrganizationId", "RemoteSystem", "RemoteOrgId", "Direction" },
                unique: true,
                filter: "\"RemoteOrgId\" IS NOT NULL AND \"Status\" <> 'revoked'");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationConnections_OrganizationId_Status",
                table: "OrganizationConnections",
                columns: new[] { "OrganizationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationConnections_VerificationCodeHash",
                table: "OrganizationConnections",
                column: "VerificationCodeHash",
                filter: "\"VerificationCodeHash\" IS NOT NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConnectionEvents");

            migrationBuilder.DropTable(
                name: "OrganizationConnections");
        }
    }
}
