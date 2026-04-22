using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddBoardNormalizedName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Boards_ProjectId_Name",
                table: "Boards");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "Boards",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Boards"
                SET "NormalizedName" = upper(btrim("Name"));
                """);

            migrationBuilder.AlterColumn<string>(
                name: "NormalizedName",
                table: "Boards",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Boards_ProjectId_NormalizedName",
                table: "Boards",
                columns: new[] { "ProjectId", "NormalizedName" },
                unique: true);

            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS "IX_Boards_ProjectId_Name_CI";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "IX_Boards_ProjectId_Name_CI"
                ON "Boards" ("ProjectId", upper("Name"));
                """);

            migrationBuilder.DropIndex(
                name: "IX_Boards_ProjectId_NormalizedName",
                table: "Boards");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "Boards");

            migrationBuilder.CreateIndex(
                name: "IX_Boards_ProjectId_Name",
                table: "Boards",
                columns: new[] { "ProjectId", "Name" });
        }
    }
}
