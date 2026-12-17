using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlanSheetDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "SheetCut",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SheetInput",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SheetMarker",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SheetOutput",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SheetStock",
                table: "PlanRows",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SheetCut",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SheetInput",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SheetMarker",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SheetOutput",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SheetStock",
                table: "PlanRows");
        }
    }
}
