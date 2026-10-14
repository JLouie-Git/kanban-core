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

            // The old schema cannot represent cancellation or rejection as distinct outcomes.
            migrationBuilder.Sql("""
                UPDATE "Statuses" SET "IsCompleted" = ("Outcome" = 1);
                """);
            migrationBuilder.DropColumn(name: "Outcome", table: "Statuses");
        }
    }
}
