using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderBook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrderBook",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Segment = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ReceivedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RequiredDate = table.Column<DateOnly>(type: "date", nullable: true),
                    StandardLeadDays = table.Column<int>(type: "int", nullable: false),
                    AdjustDays = table.Column<int>(type: "int", nullable: false),
                    ContractNo = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    MiePo = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    D365Po = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Model = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Quality = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Colour = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    Location = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Factory = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Smv = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MainCategory = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Category = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Comments = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    OpeningProduced = table.Column<int>(type: "int", nullable: false),
                    ProducedQty = table.Column<int>(type: "int", nullable: false),
                    ShippedQty = table.Column<int>(type: "int", nullable: false),
                    ShipDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Fob = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Cm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Mqc = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Cancelled = table.Column<bool>(type: "bit", nullable: false),
                    CancelledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    SourceSheet = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderBook", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrderBookMonths",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderBookMonths", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderBookMonths_OrderBook_EntryId",
                        column: x => x.EntryId,
                        principalTable: "OrderBook",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderBook_Region_RequiredDate",
                table: "OrderBook",
                columns: new[] { "Region", "RequiredDate" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderBook_TenantId",
                table: "OrderBook",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderBook_TenantId_Region_MiePo",
                table: "OrderBook",
                columns: new[] { "TenantId", "Region", "MiePo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderBookMonths_EntryId_Month",
                table: "OrderBookMonths",
                columns: new[] { "EntryId", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderBookMonths_TenantId",
                table: "OrderBookMonths",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderBookMonths");

            migrationBuilder.DropTable(
                name: "OrderBook");
        }
    }
}
