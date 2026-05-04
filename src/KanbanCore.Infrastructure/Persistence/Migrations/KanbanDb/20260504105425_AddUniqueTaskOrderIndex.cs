using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddUniqueTaskOrderIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tasks_ColumnId_Order",
                table: "Tasks");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_ColumnId_Order",
                table: "Tasks",
                columns: new[] { "ColumnId", "Order" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tasks_ColumnId_Order",
                table: "Tasks");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_ColumnId_Order",
                table: "Tasks",
                columns: new[] { "ColumnId", "Order" });
        }
    }
}
