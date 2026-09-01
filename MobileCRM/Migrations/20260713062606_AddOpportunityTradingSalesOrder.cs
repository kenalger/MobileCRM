using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddOpportunityTradingSalesOrder : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TradingSalesOrderAtUtc",
                table: "Opportunities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TradingSalesOrderId",
                table: "Opportunities",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TradingSalesOrderNo",
                table: "Opportunities",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TradingSalesOrderAtUtc",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "TradingSalesOrderId",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "TradingSalesOrderNo",
                table: "Opportunities");
        }
    }
}
