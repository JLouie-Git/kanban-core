using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddCaseInsensitiveBoardNameIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Boards_ProjectId_Name",
                table: "Boards");

            migrationBuilder.CreateIndex(
                name: "IX_Boards_ProjectId_Name",
                table: "Boards",
                columns: new[] { "ProjectId", "Name" });

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Boards_ProjectId_Name_CI"
                ON "Boards" ("ProjectId", upper("Name"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX "IX_Boards_ProjectId_Name_CI";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Boards_ProjectId_Name",
                table: "Boards");

            migrationBuilder.CreateIndex(
                name: "IX_Boards_ProjectId_Name",
                table: "Boards",
                columns: new[] { "ProjectId", "Name" },
                unique: true);
        }
    }
}
