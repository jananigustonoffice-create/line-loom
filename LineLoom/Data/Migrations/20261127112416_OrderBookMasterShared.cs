using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderBookMasterShared : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "SmvIntl",
                table: "OrderBookMasters",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            // One master for both books: merge each International row into the SL row of the same kind + name
            // (blanks filled from the International row; a model keeps the International SMV in SmvIntl), then drop the duplicate.
            migrationBuilder.Sql(@"
UPDATE s SET
    s.SmvIntl = i.Smv,
    s.Quality = ISNULL(s.Quality, i.Quality),
    s.MainCategory = ISNULL(s.MainCategory, i.MainCategory),
    s.Category = ISNULL(s.Category, i.Category),
    s.CategoryNumber = ISNULL(s.CategoryNumber, i.CategoryNumber),
    s.LeadDays = ISNULL(s.LeadDays, i.LeadDays),
    s.Factory = ISNULL(s.Factory, i.Factory),
    s.Place = ISNULL(s.Place, i.Place),
    s.Notes = ISNULL(s.Notes, i.Notes),
    s.Active = CASE WHEN s.Active = 1 OR i.Active = 1 THEN 1 ELSE 0 END
FROM OrderBookMasters s
JOIN OrderBookMasters i ON i.TenantId = s.TenantId AND i.Kind = s.Kind AND i.Name = s.Name AND i.Region = 'International'
WHERE s.Region = 'SL';

DELETE i FROM OrderBookMasters i
JOIN OrderBookMasters s ON s.TenantId = i.TenantId AND s.Kind = i.Kind AND s.Name = i.Name AND s.Region = 'SL'
WHERE i.Region = 'International';

UPDATE OrderBookMasters SET SmvIntl = Smv, Smv = NULL WHERE Region = 'International' AND Kind = 'Model';
");

            migrationBuilder.DropIndex(
                name: "IX_OrderBookMasters_TenantId_Region_Kind_Name",
                table: "OrderBookMasters");

            migrationBuilder.DropColumn(
                name: "Region",
                table: "OrderBookMasters");

            migrationBuilder.CreateIndex(
                name: "IX_OrderBookMasters_TenantId_Kind_Name",
                table: "OrderBookMasters",
                columns: new[] { "TenantId", "Kind", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OrderBookMasters_TenantId_Kind_Name",
                table: "OrderBookMasters");

            migrationBuilder.DropColumn(
                name: "SmvIntl",
                table: "OrderBookMasters");

            migrationBuilder.AddColumn<string>(
                name: "Region",
                table: "OrderBookMasters",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "SL");

            migrationBuilder.CreateIndex(
                name: "IX_OrderBookMasters_TenantId_Region_Kind_Name",
                table: "OrderBookMasters",
                columns: new[] { "TenantId", "Region", "Kind", "Name" },
                unique: true);
        }
    }
}
