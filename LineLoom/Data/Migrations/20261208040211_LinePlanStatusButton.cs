using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlanStatusButton : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ActEtd",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ax",
                table: "PlanRows",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Button",
                table: "PlanRows",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SheetStatus",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActEtd",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "Ax",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "Button",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SheetStatus",
                table: "PlanRows");
        }
    }
}
