using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class ForecastMonthRange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MonthCount",
                table: "ForecastUploads",
                type: "int",
                nullable: false,
                defaultValue: 12);

            migrationBuilder.AddColumn<int>(
                name: "M13",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M14",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M15",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M16",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M17",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M18",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M19",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M20",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M21",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M22",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M23",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "M24",
                table: "ForecastLines",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MonthCount",
                table: "ForecastUploads");

            migrationBuilder.DropColumn(
                name: "M13",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M14",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M15",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M16",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M17",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M18",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M19",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M20",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M21",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M22",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M23",
                table: "ForecastLines");

            migrationBuilder.DropColumn(
                name: "M24",
                table: "ForecastLines");
        }
    }
}
