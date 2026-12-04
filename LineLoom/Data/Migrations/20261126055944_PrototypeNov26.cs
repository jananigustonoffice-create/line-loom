using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class PrototypeNov26 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Seq",
                table: "TnaStepLibrary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "OrderSizes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Size = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderSizes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderSizes_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TnaTemplateStepPeople",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemplateStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TnaTemplateStepPeople", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TnaTemplateStepPeople_TnaTemplateSteps_TemplateStepId",
                        column: x => x.TemplateStepId,
                        principalTable: "TnaTemplateSteps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TnaTemplateStepPeople_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TnaTemplateStepPrereqs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemplateStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrerequisiteStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TnaTemplateStepPrereqs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TnaTemplateStepPrereqs_TnaTemplateSteps_PrerequisiteStepId",
                        column: x => x.PrerequisiteStepId,
                        principalTable: "TnaTemplateSteps",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TnaTemplateStepPrereqs_TnaTemplateSteps_TemplateStepId",
                        column: x => x.TemplateStepId,
                        principalTable: "TnaTemplateSteps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderSizes_OrderId",
                table: "OrderSizes",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderSizes_TenantId",
                table: "OrderSizes",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateStepPeople_TemplateStepId",
                table: "TnaTemplateStepPeople",
                column: "TemplateStepId");

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateStepPeople_TenantId",
                table: "TnaTemplateStepPeople",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateStepPeople_UserId",
                table: "TnaTemplateStepPeople",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateStepPrereqs_PrerequisiteStepId",
                table: "TnaTemplateStepPrereqs",
                column: "PrerequisiteStepId");

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateStepPrereqs_TemplateStepId",
                table: "TnaTemplateStepPrereqs",
                column: "TemplateStepId");

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateStepPrereqs_TenantId",
                table: "TnaTemplateStepPrereqs",
                column: "TenantId");

            // single pre-requisite column -> link table (a step can now have several)
            migrationBuilder.Sql(@"INSERT INTO TnaTemplateStepPrereqs (Id, TenantId, CreatedAt, CreatedBy, TemplateStepId, PrerequisiteStepId)
SELECT NEWID(), TenantId, SYSUTCDATETIME(), 'migration', Id, PrerequisiteStepId FROM TnaTemplateSteps WHERE PrerequisiteStepId IS NOT NULL");
            // four TnA stages: Material moves into Pre Production, Shipment becomes Post Production
            migrationBuilder.Sql("UPDATE TnaStepLibrary SET Stage = 'PreProduction' WHERE Stage = 'Material'");
            migrationBuilder.Sql("UPDATE TnaStepLibrary SET Stage = 'PostProduction' WHERE Stage = 'Shipment'");
            // type of order: PROVISIONAL / CONFIRMED
            migrationBuilder.Sql("UPDATE Orders SET TypeOfOrder = 'Provisional' WHERE TypeOfOrder = 'Projection'");

            migrationBuilder.DropForeignKey(
                name: "FK_TnaTemplateSteps_TnaTemplateSteps_PrerequisiteStepId",
                table: "TnaTemplateSteps");

            migrationBuilder.DropIndex(
                name: "IX_TnaTemplateSteps_PrerequisiteStepId",
                table: "TnaTemplateSteps");

            migrationBuilder.DropColumn(
                name: "PrerequisiteStepId",
                table: "TnaTemplateSteps");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PrerequisiteStepId",
                table: "TnaTemplateSteps",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TnaTemplateSteps_PrerequisiteStepId",
                table: "TnaTemplateSteps",
                column: "PrerequisiteStepId");

            migrationBuilder.AddForeignKey(
                name: "FK_TnaTemplateSteps_TnaTemplateSteps_PrerequisiteStepId",
                table: "TnaTemplateSteps",
                column: "PrerequisiteStepId",
                principalTable: "TnaTemplateSteps",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql(@"UPDATE s SET PrerequisiteStepId = (SELECT TOP 1 p.PrerequisiteStepId FROM TnaTemplateStepPrereqs p WHERE p.TemplateStepId = s.Id) FROM TnaTemplateSteps s");
            migrationBuilder.Sql("UPDATE TnaStepLibrary SET Stage = 'Shipment' WHERE Stage = 'PostProduction'");
            migrationBuilder.Sql("UPDATE Orders SET TypeOfOrder = 'Projection' WHERE TypeOfOrder = 'Provisional'");

            migrationBuilder.DropTable(
                name: "OrderSizes");

            migrationBuilder.DropTable(
                name: "TnaTemplateStepPeople");

            migrationBuilder.DropTable(
                name: "TnaTemplateStepPrereqs");

            migrationBuilder.DropColumn(
                name: "Seq",
                table: "TnaStepLibrary");

        }
    }
}
