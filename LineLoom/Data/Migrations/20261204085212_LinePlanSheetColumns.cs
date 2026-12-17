using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinePlanSheetColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Backlog",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BlComments",
                table: "PlanRows",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FabEta",
                table: "PlanRows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FixedEtd",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PackingEta",
                table: "PlanRows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Pp",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PpMeeting",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SewingEta",
                table: "PlanRows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SizeSet",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StoresAcc",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StoresFab",
                table: "PlanRows",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ThreadEta",
                table: "PlanRows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ZipEta",
                table: "PlanRows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Backlog",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "BlComments",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "FabEta",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "FixedEtd",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "PackingEta",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "Pp",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "PpMeeting",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SewingEta",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "SizeSet",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "StoresAcc",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "StoresFab",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "ThreadEta",
                table: "PlanRows");

            migrationBuilder.DropColumn(
                name: "ZipEta",
                table: "PlanRows");
        }
    }
}
