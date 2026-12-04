using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderBookMasterFactory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Factory",
                table: "OrderBookMasters",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Place",
                table: "OrderBookMasters",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Factory",
                table: "OrderBookMasters");

            migrationBuilder.DropColumn(
                name: "Place",
                table: "OrderBookMasters");
        }
    }
}
