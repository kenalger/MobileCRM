using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddInventorySnapshot : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InventoryProjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    OrganizationConnectionId = table.Column<int>(type: "integer", nullable: false),
                    RemoteProjectId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SyncedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryProjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryProjects_OrganizationConnections_OrganizationConne~",
                        column: x => x.OrganizationConnectionId,
                        principalTable: "OrganizationConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InventoryUnits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    OrganizationConnectionId = table.Column<int>(type: "integer", nullable: false),
                    InventoryProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    RemoteUnitId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnitType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UnitNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    UnitTypeCodeName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    UnitStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ListPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    FloorAreaSqm = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    LotAreaSqm = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SyncedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryUnits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryUnits_InventoryProjects_InventoryProjectId",
                        column: x => x.InventoryProjectId,
                        principalTable: "InventoryProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InventoryUnits_OrganizationConnections_OrganizationConnecti~",
                        column: x => x.OrganizationConnectionId,
                        principalTable: "OrganizationConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryProjects_OrganizationConnectionId_RemoteProjectId",
                table: "InventoryProjects",
                columns: new[] { "OrganizationConnectionId", "RemoteProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryProjects_OrganizationId_IsActive",
                table: "InventoryProjects",
                columns: new[] { "OrganizationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryUnits_InventoryProjectId_IsActive",
                table: "InventoryUnits",
                columns: new[] { "InventoryProjectId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryUnits_OrganizationConnectionId_RemoteUnitId",
                table: "InventoryUnits",
                columns: new[] { "OrganizationConnectionId", "RemoteUnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryUnits_OrganizationId_UnitType",
                table: "InventoryUnits",
                columns: new[] { "OrganizationId", "UnitType" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryUnits");

            migrationBuilder.DropTable(
                name: "InventoryProjects");
        }
    }
}
