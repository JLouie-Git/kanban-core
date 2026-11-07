using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddTaskCommentRevisionsAndPagination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TaskComments_TaskId_CreatedAt_Id",
                table: "TaskComments");

            migrationBuilder.CreateTable(
                name: "TaskCommentRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CommentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Content = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    ReplacedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskCommentRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaskCommentRevisions_TaskComments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "TaskComments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaskComments_TaskId_ParentCommentId_CreatedAt_Id",
                table: "TaskComments",
                columns: new[] { "TaskId", "ParentCommentId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_TaskCommentRevisions_CommentId",
                table: "TaskCommentRevisions",
                column: "CommentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaskCommentRevisions");

            migrationBuilder.DropIndex(
                name: "IX_TaskComments_TaskId_ParentCommentId_CreatedAt_Id",
                table: "TaskComments");

            migrationBuilder.CreateIndex(
                name: "IX_TaskComments_TaskId_CreatedAt_Id",
                table: "TaskComments",
                columns: new[] { "TaskId", "CreatedAt", "Id" });
        }
    }
}
