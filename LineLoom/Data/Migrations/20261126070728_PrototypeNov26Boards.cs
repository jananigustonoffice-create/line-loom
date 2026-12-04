using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class PrototypeNov26Boards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ItemsUpdated",
                table: "Orders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ProcessStripOverrides",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Process = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    StripId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceNo = table.Column<int>(type: "int", nullable: true),
                    ShiftDays = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessStripOverrides", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProcessStripOverrides_Strips_StripId",
                        column: x => x.StripId,
                        principalTable: "Strips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProcessStripOverrides_StripId_Process",
                table: "ProcessStripOverrides",
                columns: new[] { "StripId", "Process" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessStripOverrides_TenantId",
                table: "ProcessStripOverrides",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProcessStripOverrides");

            migrationBuilder.DropColumn(
                name: "ItemsUpdated",
                table: "Orders");
        }
    }
}
