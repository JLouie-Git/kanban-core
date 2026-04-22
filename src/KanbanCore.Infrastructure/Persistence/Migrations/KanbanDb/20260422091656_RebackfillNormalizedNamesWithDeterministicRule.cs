using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class RebackfillNormalizedNamesWithDeterministicRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "Boards"
                SET "NormalizedName" = translate(
                    btrim("Name", E' \t\n\r\f\v'),
                    'abcdefghijklmnopqrstuvwxyz',
                    'ABCDEFGHIJKLMNOPQRSTUVWXYZ')
                WHERE "NormalizedName" <> translate(
                    btrim("Name", E' \t\n\r\f\v'),
                    'abcdefghijklmnopqrstuvwxyz',
                    'ABCDEFGHIJKLMNOPQRSTUVWXYZ');
                """);

            migrationBuilder.Sql(
                """
                UPDATE "Projects"
                SET "NormalizedName" = translate(
                    btrim("Name", E' \t\n\r\f\v'),
                    'abcdefghijklmnopqrstuvwxyz',
                    'ABCDEFGHIJKLMNOPQRSTUVWXYZ')
                WHERE "NormalizedName" <> translate(
                    btrim("Name", E' \t\n\r\f\v'),
                    'abcdefghijklmnopqrstuvwxyz',
                    'ABCDEFGHIJKLMNOPQRSTUVWXYZ');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
