using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.IdentityDb
{
    /// <inheritdoc />
    public partial class UpdateUserTableEmailIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "EmailIndex",
                table: "AspNetUsers");

            migrationBuilder.Sql("""
                WITH duplicates AS (
                    SELECT
                        "Id",
                        "NormalizedEmail",
                        ROW_NUMBER() OVER (
                            PARTITION BY "NormalizedEmail"
                            ORDER BY "CreatedAt", "Id"
                        ) AS rn
                    FROM "AspNetUsers"
                    WHERE "NormalizedEmail" IS NOT NULL
                )
                UPDATE "AspNetUsers" AS u
                SET
                    "Email" = u."Id" || '@email.invalid',
                    "NormalizedEmail" = UPPER(u."Id" || '@email.invalid')
                FROM duplicates AS d
                WHERE u."Id" = d."Id"
                AND d.rn > 1;
             """);

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail",
                unique: true,
                filter: "\"NormalizedEmail\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "EmailIndex",
                table: "AspNetUsers");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");
        }
    }
}
