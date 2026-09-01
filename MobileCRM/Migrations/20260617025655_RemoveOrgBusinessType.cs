using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class RemoveOrgBusinessType : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // BusinessType was folded into OrganizationType (single org axis).
            // Preserve single-item behavior: any org that was Realty-by-business-type
            // but never set an OrganizationType is promoted to REALTY before we drop
            // the column, so the opportunity item rule (REALTY → exactly one item)
            // keeps holding. Orgs that already have an OrganizationType are left as-is.
            migrationBuilder.Sql(
                "UPDATE \"Organizations\" SET \"OrganizationType\" = 'REALTY' " +
                "WHERE \"OrganizationType\" IS NULL AND \"BusinessType\" = 'Realty';");

            migrationBuilder.DropColumn(
                name: "BusinessType",
                table: "Organizations");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BusinessType",
                table: "Organizations",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Trading");

            // Best-effort restore: derive the old BusinessType from OrganizationType.
            migrationBuilder.Sql(
                "UPDATE \"Organizations\" SET \"BusinessType\" = " +
                "CASE WHEN \"OrganizationType\" = 'REALTY' THEN 'Realty' ELSE 'Trading' END;");
        }
    }
}
