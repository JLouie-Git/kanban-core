using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddProjectNormalizedName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Projects_OwnerUserId_Name",
                table: "Projects");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "Projects",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Projects"
                SET "NormalizedName" = upper(btrim("Name"));
                """);

            migrationBuilder.AlterColumn<string>(
                name: "NormalizedName",
                table: "Projects",
                type: "character varying(128)",
                maxLength: 128,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_OwnerUserId_NormalizedName",
                table: "Projects",
                columns: new[] { "OwnerUserId", "NormalizedName" },
                unique: true);

            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS "IX_Projects_OwnerUserId_Name_CI";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Projects_OwnerUserId_Name_CI"
                ON "Projects" ("OwnerUserId", upper("Name"));
                """);

            migrationBuilder.DropIndex(
                name: "IX_Projects_OwnerUserId_NormalizedName",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "Projects");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_OwnerUserId_Name",
                table: "Projects",
                columns: new[] { "OwnerUserId", "Name" });
        }
    }
}
