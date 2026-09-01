using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MobileCRM.Migrations
{
    public partial class DropReservationPaymentTables : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReservationPaymentPlans");

            migrationBuilder.DropTable(
                name: "ReservationPaymentTransactions");

            migrationBuilder.DropTable(
                name: "ReservationPaymentScheduleRows");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReservationPaymentPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    BalanceAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BalancePercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    BalloonDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BalloonPayment = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BalloonTerm = table.Column<int>(type: "integer", nullable: false),
                    ComputedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ComputedByUserId = table.Column<int>(type: "integer", nullable: false),
                    DownPaymentAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DownPaymentPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    FinancingSplit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    IsBankFinancing = table.Column<bool>(type: "boolean", nullable: false),
                    IsPagIbigFinancing = table.Column<bool>(type: "boolean", nullable: false),
                    LessReservationFee = table.Column<bool>(type: "boolean", nullable: false),
                    MonthlyEquity = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MonthlyFromDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MonthlyPaymentOverride = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    MonthlyToDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    NetEquity = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NumberOfMonths = table.Column<int>(type: "integer", nullable: false),
                    PaymentMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PaymentOption = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReservationFeeAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalContractPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReservationPaymentPlans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReservationPaymentPlans_Reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReservationPaymentScheduleRows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DueDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FromDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Term = table.Column<int>(type: "integer", nullable: false),
                    ToDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReservationPaymentScheduleRows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReservationPaymentScheduleRows_Reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReservationPaymentTransactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    PaymentScheduleRowId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PaymentDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReferenceNo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Remarks = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReservationPaymentTransactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReservationPaymentTransactions_ReservationPaymentScheduleRo~",
                        column: x => x.PaymentScheduleRowId,
                        principalTable: "ReservationPaymentScheduleRows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ReservationPaymentTransactions_Reservations_ReservationId",
                        column: x => x.ReservationId,
                        principalTable: "Reservations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReservationPaymentTransactions_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReservationPaymentPlans_ReservationId",
                table: "ReservationPaymentPlans",
                column: "ReservationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReservationPaymentScheduleRows_ReservationId_DueDate_Term",
                table: "ReservationPaymentScheduleRows",
                columns: new[] { "ReservationId", "DueDate", "Term" });

            migrationBuilder.CreateIndex(
                name: "IX_ReservationPaymentScheduleRows_ReservationId_Type",
                table: "ReservationPaymentScheduleRows",
                columns: new[] { "ReservationId", "Type" });

            migrationBuilder.CreateIndex(
                name: "IX_ReservationPaymentTransactions_CreatedByUserId",
                table: "ReservationPaymentTransactions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReservationPaymentTransactions_PaymentScheduleRowId",
                table: "ReservationPaymentTransactions",
                column: "PaymentScheduleRowId");

            migrationBuilder.CreateIndex(
                name: "IX_ReservationPaymentTransactions_ReservationId_Stage_PaymentD~",
                table: "ReservationPaymentTransactions",
                columns: new[] { "ReservationId", "Stage", "PaymentDate" });
        }
    }
}
