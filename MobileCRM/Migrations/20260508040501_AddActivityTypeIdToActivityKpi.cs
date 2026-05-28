using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddActivityTypeIdToActivityKpi : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ActivityTypeId",
                table: "ActivityKpis",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityKpis_ActivityTypeId",
                table: "ActivityKpis",
                column: "ActivityTypeId");

            migrationBuilder.AddForeignKey(
                name: "FK_ActivityKpis_ActivityTypes_ActivityTypeId",
                table: "ActivityKpis",
                column: "ActivityTypeId",
                principalTable: "ActivityTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Backfill: link existing ActivityKpi rows to the matching ActivityType
            // within the same organization, by case-insensitive name. Rows without
            // a match (e.g. legacy types not seeded) stay NULL and continue to
            // display the legacy ActivityType string until manually re-linked.
            migrationBuilder.Sql(@"
                UPDATE ""ActivityKpis"" AS k
                SET ""ActivityTypeId"" = at.""Id""
                FROM ""ActivityTypes"" AS at
                WHERE at.""OrganizationId"" = k.""OrganizationId""
                  AND LOWER(at.""Name"") = LOWER(k.""ActivityType"")
                  AND k.""ActivityTypeId"" IS NULL;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ActivityKpis_ActivityTypes_ActivityTypeId",
                table: "ActivityKpis");

            migrationBuilder.DropIndex(
                name: "IX_ActivityKpis_ActivityTypeId",
                table: "ActivityKpis");

            migrationBuilder.DropColumn(
                name: "ActivityTypeId",
                table: "ActivityKpis");
        }
    }
}
