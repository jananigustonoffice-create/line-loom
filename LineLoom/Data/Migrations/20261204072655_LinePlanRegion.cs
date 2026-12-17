using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlanRegion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PlanHolidays_TenantId_Date",
                table: "PlanHolidays");

            migrationBuilder.AddColumn<string>(
                name: "Region",
                table: "PlanLines",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "SL");

            migrationBuilder.AddColumn<string>(
                name: "Region",
                table: "PlanHolidays",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "SL");

            migrationBuilder.CreateIndex(
                name: "IX_PlanHolidays_TenantId_Region_Date",
                table: "PlanHolidays",
                columns: new[] { "TenantId", "Region", "Date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PlanHolidays_TenantId_Region_Date",
                table: "PlanHolidays");

            migrationBuilder.DropColumn(
                name: "Region",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "Region",
                table: "PlanHolidays");

            migrationBuilder.CreateIndex(
                name: "IX_PlanHolidays_TenantId_Date",
                table: "PlanHolidays",
                columns: new[] { "TenantId", "Date" },
                unique: true);
        }
    }
}
