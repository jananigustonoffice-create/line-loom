using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class ForecastModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ForecastBudgets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    Minutes = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForecastBudgets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ForecastCategoryPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    CategoryNumber = table.Column<int>(type: "int", nullable: false),
                    OutputPerLine = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Lines = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    BackupLine = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    BasedModel = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForecastCategoryPlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ForecastSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    WorkMonths = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForecastSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ForecastUploads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    SnapshotDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FirstMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceFile = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SourceSheet = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    LineCount = table.Column<int>(type: "int", nullable: false),
                    TotalPcs = table.Column<long>(type: "bigint", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForecastUploads", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ForecastLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UploadId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Model = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Quality = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Colour = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    FileSmv = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    FileCategory = table.Column<int>(type: "int", nullable: true),
                    M1 = table.Column<int>(type: "int", nullable: false),
                    M2 = table.Column<int>(type: "int", nullable: false),
                    M3 = table.Column<int>(type: "int", nullable: false),
                    M4 = table.Column<int>(type: "int", nullable: false),
                    M5 = table.Column<int>(type: "int", nullable: false),
                    M6 = table.Column<int>(type: "int", nullable: false),
                    M7 = table.Column<int>(type: "int", nullable: false),
                    M8 = table.Column<int>(type: "int", nullable: false),
                    M9 = table.Column<int>(type: "int", nullable: false),
                    M10 = table.Column<int>(type: "int", nullable: false),
                    M11 = table.Column<int>(type: "int", nullable: false),
                    M12 = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForecastLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ForecastLines_ForecastUploads_UploadId",
                        column: x => x.UploadId,
                        principalTable: "ForecastUploads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ForecastBudgets_TenantId",
                table: "ForecastBudgets",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ForecastBudgets_TenantId_Region_Month",
                table: "ForecastBudgets",
                columns: new[] { "TenantId", "Region", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ForecastCategoryPlans_TenantId",
                table: "ForecastCategoryPlans",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ForecastCategoryPlans_TenantId_Region_CategoryNumber",
                table: "ForecastCategoryPlans",
                columns: new[] { "TenantId", "Region", "CategoryNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ForecastLines_TenantId",
                table: "ForecastLines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ForecastLines_UploadId",
                table: "ForecastLines",
                column: "UploadId");

            migrationBuilder.CreateIndex(
                name: "IX_ForecastSettings_TenantId",
                table: "ForecastSettings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ForecastSettings_TenantId_Region",
                table: "ForecastSettings",
                columns: new[] { "TenantId", "Region" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ForecastUploads_TenantId",
                table: "ForecastUploads",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ForecastUploads_TenantId_Region_SnapshotDate",
                table: "ForecastUploads",
                columns: new[] { "TenantId", "Region", "SnapshotDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ForecastBudgets");

            migrationBuilder.DropTable(
                name: "ForecastCategoryPlans");

            migrationBuilder.DropTable(
                name: "ForecastLines");

            migrationBuilder.DropTable(
                name: "ForecastSettings");

            migrationBuilder.DropTable(
                name: "ForecastUploads");
        }
    }
}
