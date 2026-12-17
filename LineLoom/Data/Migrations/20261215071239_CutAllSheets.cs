using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class CutAllSheets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CutOwner",
                table: "PlanRows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FabricNote1",
                table: "PlanRows",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FabricNote2",
                table: "PlanRows",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "MarkerPlan",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrimNote",
                table: "PlanRows",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CutAt",
                table: "PlanLines",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CutOwner",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "FabricNote1",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "FabricNote2",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "MarkerPlan",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "TrimNote",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "CutAt",
                table: "PlanLines");
        }
    }
}
