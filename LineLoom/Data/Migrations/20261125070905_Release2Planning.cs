using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <inheritdoc />
    public partial class Release2Planning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Anchor",
                table: "TnaStepLibrary",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LearningCurveId",
                table: "Strips",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Strips_LearningCurveId",
                table: "Strips",
                column: "LearningCurveId");

            migrationBuilder.AddForeignKey(
                name: "FK_Strips_LearningCurves_LearningCurveId",
                table: "Strips",
                column: "LearningCurveId",
                principalTable: "LearningCurves",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        
            // Existing step-library rows: infer the plan anchor from the seeded names.
            migrationBuilder.Sql("UPDATE TnaStepLibrary SET Anchor='PCD' WHERE Name LIKE '%(PCD)%' AND Anchor IS NULL");
            migrationBuilder.Sql("UPDATE TnaStepLibrary SET Anchor='PSD' WHERE Name LIKE '%(PSD)%' AND Anchor IS NULL");
            migrationBuilder.Sql("UPDATE TnaStepLibrary SET Anchor='PED' WHERE Name LIKE '%(PED)%' AND Anchor IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Strips_LearningCurves_LearningCurveId",
                table: "Strips");

            migrationBuilder.DropIndex(
                name: "IX_Strips_LearningCurveId",
                table: "Strips");

            migrationBuilder.DropColumn(
                name: "Anchor",
                table: "TnaStepLibrary");

            migrationBuilder.DropColumn(
                name: "LearningCurveId",
                table: "Strips");
        }
    }
}
