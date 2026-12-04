using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LineLoom.Data.Migrations
{
    /// <summary>Audit records are append-only (G-09, US-085): the database itself refuses UPDATE and DELETE on AuditLogs.</summary>
    public partial class AuditAppendOnly : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
CREATE TRIGGER dbo.TR_AuditLogs_AppendOnly ON dbo.AuditLogs
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    RAISERROR('AuditLogs is append-only: updates and deletes are not allowed.', 16, 1);
    ROLLBACK TRANSACTION;
END");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER dbo.TR_AuditLogs_AppendOnly");
        }
    }
}
