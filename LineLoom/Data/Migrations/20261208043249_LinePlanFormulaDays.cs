using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlanFormulaDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CutBefore",
                table: "PlanLines",
                type: "int",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<int>(
                name: "DueBefore",
                table: "PlanLines",
                type: "int",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<int>(
                name: "ExFactoryAfter",
                table: "PlanLines",
                type: "int",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<int>(
                name: "InputBefore",
                table: "PlanLines",
                type: "int",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "MarkerBefore",
                table: "PlanLines",
                type: "int",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<int>(
                name: "StockAfter",
                table: "PlanLines",
                type: "int",
                nullable: false,
                defaultValue: 4);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CutBefore",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "DueBefore",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "ExFactoryAfter",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "InputBefore",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "MarkerBefore",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "StockAfter",
                table: "PlanLines");
        }
    }
}
