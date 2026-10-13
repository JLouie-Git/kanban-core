using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AutoBoardCompletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CompletedAt",
                table: "Boards",
                type: "timestamp with time zone",
                nullable: true);

            // Historical completion times are unavailable; record the migration time
            // for boards whose current active tasks are already all completed.
            migrationBuilder.Sql("""
                UPDATE "Boards" AS board
                SET "CompletedAt" = CURRENT_TIMESTAMP
                WHERE EXISTS (
                    SELECT 1 FROM "Tasks" AS task
                    WHERE task."BoardId" = board."Id" AND task."IsActive")
                  AND NOT EXISTS (
                    SELECT 1 FROM "Tasks" AS task
                    JOIN "Statuses" AS status ON status."Id" = task."StatusId"
                    WHERE task."BoardId" = board."Id" AND task."IsActive" AND NOT status."IsCompleted");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompletedAt",
                table: "Boards");
        }
    }
}
