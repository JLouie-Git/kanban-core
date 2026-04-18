using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddCaseInsensitiveProjectNameIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Projects_OwnerUserId_Name",
                table: "Projects");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_OwnerUserId_Name",
                table: "Projects",
                columns: new[] { "OwnerUserId", "Name" });

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Projects_OwnerUserId_Name_CI"
                ON "Projects" ("OwnerUserId", lower("Name"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX "IX_Projects_OwnerUserId_Name_CI";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Projects_OwnerUserId_Name",
                table: "Projects");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_OwnerUserId_Name",
                table: "Projects",
                columns: new[] { "OwnerUserId", "Name" },
                unique: true);
        }
    }
}
