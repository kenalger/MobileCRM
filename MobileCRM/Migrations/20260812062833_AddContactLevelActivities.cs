using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    /// <summary>
    /// Lets an activity exist against a contact that has no deal yet.
    ///
    /// Two columns are denormalized onto Activities:
    ///   OrganizationId — the tenant key. Previously reachable only by joining
    ///                    through Opportunities, which stops working the moment
    ///                    DealId can be NULL.
    ///   PersonId       — the contact. Stamped from the deal for existing rows so
    ///                    a contact's timeline reads without an Opportunity hop.
    ///
    /// Hand-edited after scaffolding: EF generated OrganizationId as NOT NULL
    /// DEFAULT 0, which would have stamped every existing row with org 0 and then
    /// failed when the FK to Organizations was added. The column is therefore
    /// added nullable, backfilled, and only then tightened to NOT NULL.
    /// </summary>
    public partial class AddContactLevelActivities : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) A deal-less activity is now representable.
            migrationBuilder.AlterColumn<Guid>(
                name: "DealId",
                table: "Activities",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            // 2) Add both new columns NULLABLE so existing rows survive.
            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Activities",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PersonId",
                table: "Activities",
                type: "uuid",
                nullable: true);

            // 3) Backfill from the deal each activity already hangs off. Every
            //    existing row has a non-null DealId enforced by the pre-existing
            //    FK, so OrganizationId reaches 100% coverage and the NOT NULL
            //    tightening below cannot fail. PersonId stays nullable — a deal
            //    with no contact attached legitimately yields NULL.
            migrationBuilder.Sql(@"
                UPDATE ""Activities"" a
                SET ""OrganizationId"" = o.""OrganizationId"",
                    ""PersonId""       = o.""PersonId""
                FROM ""Opportunities"" o
                WHERE a.""DealId"" = o.""Id"";
            ");

            // 4) Now that every row carries a real tenant, tighten the column.
            migrationBuilder.AlterColumn<int>(
                name: "OrganizationId",
                table: "Activities",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            // 5) Indexes after the backfill so they are built once, populated.
            migrationBuilder.CreateIndex(
                name: "IX_Activities_OrganizationId_SalesPersonId_Timestamp",
                table: "Activities",
                columns: new[] { "OrganizationId", "SalesPersonId", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_OrganizationId_Timestamp",
                table: "Activities",
                columns: new[] { "OrganizationId", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_PersonId_Timestamp",
                table: "Activities",
                columns: new[] { "PersonId", "Timestamp" });

            // An activity must hang off a deal or a contact. "Neither" would be
            // invisible to every read path.
            migrationBuilder.AddCheckConstraint(
                name: "CK_Activities_DealOrPerson",
                table: "Activities",
                sql: "\"DealId\" IS NOT NULL OR \"PersonId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_Organizations_OrganizationId",
                table: "Activities",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_Persons_PersonId",
                table: "Activities",
                column: "PersonId",
                principalTable: "Persons",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Activities_Organizations_OrganizationId",
                table: "Activities");

            migrationBuilder.DropForeignKey(
                name: "FK_Activities_Persons_PersonId",
                table: "Activities");

            migrationBuilder.DropIndex(
                name: "IX_Activities_OrganizationId_SalesPersonId_Timestamp",
                table: "Activities");

            migrationBuilder.DropIndex(
                name: "IX_Activities_OrganizationId_Timestamp",
                table: "Activities");

            migrationBuilder.DropIndex(
                name: "IX_Activities_PersonId_Timestamp",
                table: "Activities");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Activities_DealOrPerson",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "PersonId",
                table: "Activities");

            // ⚠️ DESTRUCTIVE. A contact-level activity has no deal and simply
            // cannot be represented once DealId is NOT NULL again. Without this
            // delete the AlterColumn below fails outright; with it, rolling back
            // discards any pre-deal activity logged since this migration ran.
            // Export those rows first if a rollback is ever needed for real.
            migrationBuilder.Sql(@"DELETE FROM ""Activities"" WHERE ""DealId"" IS NULL;");

            migrationBuilder.AlterColumn<Guid>(
                name: "DealId",
                table: "Activities",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
