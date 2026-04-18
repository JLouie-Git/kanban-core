using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    [DbContext(typeof(KanbanDbContext))]
    [Migration("20260418173500_UseUpperCaseProjectNameIndex")]
    public partial class UseUpperCaseProjectNameIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX "IX_Projects_OwnerUserId_Name_CI";
                """);

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Projects_OwnerUserId_Name_CI"
                ON "Projects" ("OwnerUserId", upper("Name"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX "IX_Projects_OwnerUserId_Name_CI";
                """);

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Projects_OwnerUserId_Name_CI"
                ON "Projects" ("OwnerUserId", lower("Name"));
                """);
        }
    }
}
