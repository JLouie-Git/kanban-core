using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class StatusOrdering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "Statuses",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT "Id", ROW_NUMBER() OVER (
                        PARTITION BY "BoardId" ORDER BY "Name", "Id") AS position
                    FROM "Statuses"
                )
                UPDATE "Statuses" AS status
                SET "Order" = ranked.position
                FROM ranked WHERE status."Id" = ranked."Id";
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Statuses_Order",
                table: "Statuses",
                sql: "\"Order\" >= 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Statuses_Order",
                table: "Statuses");

            migrationBuilder.DropColumn(
                name: "Order",
                table: "Statuses");
        }
    }
}
