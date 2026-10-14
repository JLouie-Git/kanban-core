using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class StatusOutcomesAndFinishedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "CompletedAt",
                table: "Tasks",
                newName: "FinishedAt");

            migrationBuilder.RenameColumn(
                name: "CompletedAt",
                table: "Boards",
                newName: "FinishedAt");

            migrationBuilder.AddColumn<int>(
                name: "Outcome",
                table: "Statuses",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Preserve the explicitly configured flag; user-defined names imply no outcome.
            migrationBuilder.Sql("""
                UPDATE "Statuses" SET "Outcome" = CASE WHEN "IsCompleted" THEN 1 ELSE 0 END;
                """);
            migrationBuilder.DropColumn(name: "IsCompleted", table: "Statuses");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Statuses_Outcome",
                table: "Statuses",
                sql: "\"Outcome\" IN (0, 1, 2, 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep status outcomes stable through the check and schema rollback.
            // The legacy schema cannot preserve cancellation or rejection history.
            migrationBuilder.Sql("""
                LOCK TABLE "Statuses" IN ACCESS EXCLUSIVE MODE;
                DO $rollback$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Statuses" WHERE "Outcome" IN (2, 3)) THEN
                        RAISE EXCEPTION 'Cannot roll back status outcomes while Cancelled or Rejected statuses exist.'
                            USING ERRCODE = '23514',
                                  HINT = 'Change these statuses to None or Completed through the application before retrying rollback.';
                    END IF;
                END;
                $rollback$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Statuses_Outcome",
                table: "Statuses");

            migrationBuilder.RenameColumn(
                name: "FinishedAt",
                table: "Tasks",
                newName: "CompletedAt");

            migrationBuilder.RenameColumn(
                name: "FinishedAt",
                table: "Boards",
                newName: "CompletedAt");

            migrationBuilder.AddColumn<bool>(
                name: "IsCompleted",
                table: "Statuses",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Only legacy-compatible outcomes remain after the guard.
            migrationBuilder.Sql("""
                UPDATE "Statuses" SET "IsCompleted" = ("Outcome" = 1);
                """);
            migrationBuilder.DropColumn(name: "Outcome", table: "Statuses");
        }
    }
}
