using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderTnaNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "TnaNoSeq");

            migrationBuilder.AddColumn<int>(
                name: "TnaNo",
                table: "Orders",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_TenantId_TnaNo",
                table: "Orders",
                columns: new[] { "TenantId", "TnaNo" },
                unique: true,
                filter: "[TnaNo] IS NOT NULL");

            // Orders that already have a TnA get their numbers now (oldest first); the sequence then continues after the highest one.
            migrationBuilder.Sql(@"
WITH x AS (SELECT Id, ROW_NUMBER() OVER (ORDER BY CreatedAt, Id) AS n FROM Orders WHERE TnaTemplateId IS NOT NULL)
UPDATE o SET TnaNo = x.n FROM Orders o JOIN x ON o.Id = x.Id;");
            migrationBuilder.Sql(@"
DECLARE @next int = (SELECT ISNULL(MAX(TnaNo), 0) + 1 FROM Orders);
DECLARE @sql nvarchar(200) = N'ALTER SEQUENCE TnaNoSeq RESTART WITH ' + CAST(@next AS nvarchar(20));
EXEC sp_executesql @sql;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_TenantId_TnaNo",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "TnaNo",
                table: "Orders");

            migrationBuilder.DropSequence(
                name: "TnaNoSeq");
        }
    }
}
