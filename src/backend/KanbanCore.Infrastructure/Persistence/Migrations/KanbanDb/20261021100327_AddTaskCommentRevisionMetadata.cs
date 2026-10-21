using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddTaskCommentRevisionMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TaskCommentRevisions_CommentId",
                table: "TaskCommentRevisions");

            migrationBuilder.AddColumn<int>(
                name: "RevisionCount",
                table: "TaskComments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "EditorUserId",
                table: "TaskCommentRevisions",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "RevisionNumber",
                table: "TaskCommentRevisions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Existing edits were author-only; preserve their order and continue numbering.
            migrationBuilder.Sql("""
                WITH numbered AS (
                    SELECT "Id", ROW_NUMBER() OVER (
                        PARTITION BY "CommentId" ORDER BY "ReplacedAt", "Id") AS number
                    FROM "TaskCommentRevisions"
                )
                UPDATE "TaskCommentRevisions" r
                SET "RevisionNumber" = n.number, "EditorUserId" = c."AuthorUserId"
                FROM numbered n, "TaskComments" c
                WHERE r."Id" = n."Id" AND r."CommentId" = c."Id";

                UPDATE "TaskComments" c
                SET "RevisionCount" = revisions.total
                FROM (
                    SELECT "CommentId", COUNT(*)::integer AS total
                    FROM "TaskCommentRevisions" GROUP BY "CommentId"
                ) revisions
                WHERE c."Id" = revisions."CommentId";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TaskCommentRevisions_CommentId_RevisionNumber",
                table: "TaskCommentRevisions",
                columns: new[] { "CommentId", "RevisionNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TaskCommentRevisions_CommentId_RevisionNumber",
                table: "TaskCommentRevisions");

            migrationBuilder.DropColumn(
                name: "RevisionCount",
                table: "TaskComments");

            migrationBuilder.DropColumn(
                name: "EditorUserId",
                table: "TaskCommentRevisions");

            migrationBuilder.DropColumn(
                name: "RevisionNumber",
                table: "TaskCommentRevisions");

            migrationBuilder.CreateIndex(
                name: "IX_TaskCommentRevisions_CommentId",
                table: "TaskCommentRevisions",
                column: "CommentId");
        }
    }
}
