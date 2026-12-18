using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class CalendarSheetState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SheetClosed",
                table: "PlanHolidays",
                type: "bit",
                nullable: true);
            // the holidays already in the calendar are in the Excel dates; what is changed from 18-Dec-2026 moves the plan
            migrationBuilder.Sql("UPDATE PlanHolidays SET SheetClosed = Closed WHERE CreatedAt < '2026-12-18'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SheetClosed",
                table: "PlanHolidays");
        }
    }
}
