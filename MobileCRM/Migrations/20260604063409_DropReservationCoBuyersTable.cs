using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class DropReservationCoBuyersTable : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The table was already manually dropped on 2026-06-04; use IF EXISTS so
            // the migration is idempotent and replays cleanly on a fresh DB.
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"ReservationCoBuyers\" CASCADE;");

            // Pdms push-tracking columns landed on the model before any migration
            // captured them — fold the catch-up into this same migration so we
            // don't leave the snapshot ahead of the schema.
            migrationBuilder.Sql(
                "ALTER TABLE \"Reservations\" " +
                "ADD COLUMN IF NOT EXISTS \"PushedToPdmsAtUtc\" timestamp with time zone NULL, " +
                "ADD COLUMN IF NOT EXISTS \"RemotePdmsReservationId\" uuid NULL;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PushedToPdmsAtUtc",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "RemotePdmsReservationId",
                table: "Reservations");

            migrationBuilder.CreateTable(
                name: "ReservationCoBuyers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReservationCoBuyers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReservationCoBuyers_Reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReservationCoBuyers_ReservationId_SortOrder",
                table: "ReservationCoBuyers",
                columns: new[] { "ReservationId", "SortOrder" });
        }
    }
}
