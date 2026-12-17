using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlanCalendarLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlanCalendarYears",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Locked = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanCalendarYears", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanCalendarYears_TenantId",
                table: "PlanCalendarYears",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanCalendarYears_TenantId_Region_Year",
                table: "PlanCalendarYears",
                columns: new[] { "TenantId", "Region", "Year" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanCalendarYears");
        }
    }
}
