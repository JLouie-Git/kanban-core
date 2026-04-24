using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddUniqueColumnOrderIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Columns_BoardId_Order",
                table: "Columns");

            migrationBuilder.CreateIndex(
                name: "IX_Columns_BoardId_Order",
                table: "Columns",
                columns: new[] { "BoardId", "Order" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Columns_BoardId_Order",
                table: "Columns");

            migrationBuilder.CreateIndex(
                name: "IX_Columns_BoardId_Order",
                table: "Columns",
                columns: new[] { "BoardId", "Order" });
        }
    }
}
