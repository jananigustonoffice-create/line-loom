using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlanHolidays",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanHolidays", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Factory = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Operators = table.Column<int>(type: "int", nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    Attendance = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Spread = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Efficiency = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FreeFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanLines", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanRows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    Ct = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Cust = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Prio = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    MiePo = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    D365Po = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Model = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FabricQul = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Color = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Smv = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Etd = table.Column<DateOnly>(type: "date", nullable: true),
                    Confirmed = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Exw = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    PlannedEff = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Eff = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Operators = table.Column<int>(type: "int", nullable: true),
                    ExtraDays = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CutQty = table.Column<int>(type: "int", nullable: false),
                    InputQty = table.Column<int>(type: "int", nullable: false),
                    OutputQty = table.Column<int>(type: "int", nullable: false),
                    Fab = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    SewingTrims = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Zip = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Thread = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    PackingTrims = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanRows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanRows_PlanLines_LineId",
                        column: x => x.LineId,
                        principalTable: "PlanLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanHolidays_TenantId",
                table: "PlanHolidays",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanHolidays_TenantId_Date",
                table: "PlanHolidays",
                columns: new[] { "TenantId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_TenantId",
                table: "PlanLines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_TenantId_Factory_Name",
                table: "PlanLines",
                columns: new[] { "TenantId", "Factory", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanRows_LineId_Seq",
                table: "PlanRows",
                columns: new[] { "LineId", "Seq" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanRows_TenantId",
                table: "PlanRows",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanHolidays");

            migrationBuilder.DropTable(
                name: "PlanRows");

            migrationBuilder.DropTable(
                name: "PlanLines");
        }
    }
}
