using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class UniqueStatusOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Statuses_Order",
                table: "Statuses");

            // Preserve the current display order while repairing duplicates and deletion gaps.
            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT "Id", ROW_NUMBER() OVER (
                        PARTITION BY "BoardId" ORDER BY "Order", "Name", "Id") AS position
                    FROM "Statuses"
                )
                UPDATE "Statuses" AS status
                SET "Order" = ranked.position
                FROM ranked WHERE status."Id" = ranked."Id";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Statuses_BoardId_Order",
                table: "Statuses",
                columns: new[] { "BoardId", "Order" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Statuses_BoardId_Order",
                table: "Statuses");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Statuses_Order",
                table: "Statuses",
                sql: "\"Order\" >= 1");
        }
    }
}
