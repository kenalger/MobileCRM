using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddOpportunityTradingSoApproval : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TradingSoApprovalNotifiedAtUtc",
                table: "Opportunities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TradingSoApprovedAtUtc",
                table: "Opportunities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TradingSoApprovedStatus",
                table: "Opportunities",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_OrganizationId_TradingSalesOrderId",
                table: "Opportunities",
                columns: new[] { "OrganizationId", "TradingSalesOrderId" },
                filter: "\"TradingSalesOrderId\" IS NOT NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Opportunities_OrganizationId_TradingSalesOrderId",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "TradingSoApprovalNotifiedAtUtc",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "TradingSoApprovedAtUtc",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "TradingSoApprovedStatus",
                table: "Opportunities");
        }
    }
}
