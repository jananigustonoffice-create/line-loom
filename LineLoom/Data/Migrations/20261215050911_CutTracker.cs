using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class CutTracker : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CutRemark",
                table: "PlanRows",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FabricReady",
                table: "PlanRows",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FeedDate",
                table: "PlanRows",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MarkerReady",
                table: "PlanRows",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ReceivedQty",
                table: "PlanRows",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SentQty",
                table: "PlanRows",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TransferRef",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CutRemark",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "FabricReady",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "FeedDate",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "MarkerReady",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "ReceivedQty",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SentQty",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "TransferRef",
                table: "PlanRows");
        }
    }
}
