using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class AddReservationPdmsPushTracking : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Phase 15 — handoff tracking. Set when the rep clicks "Send to PDMS"
            // so the same reservation can't be double-pushed. RemotePdmsReservationId
            // stores the uuid PDMS minted on its side for the row.
            //
            // We use IF NOT EXISTS because an earlier in-flight attempt at this
            // migration already landed these columns on this database, but the
            // matching __EFMigrationsHistory row was lost when the migration
            // file was rolled back / regenerated. The model snapshot has been
            // tracking them all along — making this Up() idempotent lets the
            // history row catch up without the typical AddColumn collision.
            migrationBuilder.Sql(@"
                ALTER TABLE ""Reservations""
                ADD COLUMN IF NOT EXISTS ""PushedToPdmsAtUtc"" timestamp with time zone NULL;

                ALTER TABLE ""Reservations""
                ADD COLUMN IF NOT EXISTS ""RemotePdmsReservationId"" uuid NULL;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                ALTER TABLE ""Reservations"" DROP COLUMN IF EXISTS ""RemotePdmsReservationId"";
                ALTER TABLE ""Reservations"" DROP COLUMN IF EXISTS ""PushedToPdmsAtUtc"";
            ");
        }
    }
}
