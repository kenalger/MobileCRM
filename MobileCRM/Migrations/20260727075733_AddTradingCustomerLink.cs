using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddTradingCustomerLink : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TradingCustomerLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<int>(type: "integer", nullable: false),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ErpCompanyId = table.Column<int>(type: "integer", nullable: false),
                    ErpCustomerId = table.Column<long>(type: "bigint", nullable: false),
                    ErpCustomerName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    OrganizationConnectionId = table.Column<int>(type: "integer", nullable: true),
                    LinkedByUserId = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LinkedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingCustomerLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TradingCustomerLinks_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TradingCustomerLinks_Persons_PersonId",
                        column: x => x.PersonId,
                        principalTable: "Persons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TradingCustomerLinks_OrganizationId_ErpCompanyId_IsActive",
                table: "TradingCustomerLinks",
                columns: new[] { "OrganizationId", "ErpCompanyId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingCustomerLinks_OrganizationId_ErpCustomerId",
                table: "TradingCustomerLinks",
                columns: new[] { "OrganizationId", "ErpCustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingCustomerLinks_OrganizationId_PersonId_ErpCompanyId",
                table: "TradingCustomerLinks",
                columns: new[] { "OrganizationId", "PersonId", "ErpCompanyId" },
                unique: true,
                filter: "\"IsActive\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_TradingCustomerLinks_PersonId",
                table: "TradingCustomerLinks",
                column: "PersonId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TradingCustomerLinks");
        }
    }
}
