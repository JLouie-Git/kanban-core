using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddTaskComments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TaskComments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentCommentId = table.Column<Guid>(type: "uuid", nullable: true),
                    AuthorUserId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Content = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    IsRoot = table.Column<bool>(type: "boolean", nullable: false, computedColumnSql: "\"ParentCommentId\" IS NULL", stored: true),
                    ParentIsRoot = table.Column<bool>(type: "boolean", nullable: false, computedColumnSql: "TRUE", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskComments", x => x.Id);
                    table.UniqueConstraint("AK_TaskComments_TaskId_Id_IsRoot", x => new { x.TaskId, x.Id, x.IsRoot });
                    table.CheckConstraint("CK_TaskComments_Content", "\"Content\" ~ '[^[:space:]]'");
                    table.CheckConstraint("CK_TaskComments_NotSelfParent", "\"ParentCommentId\" IS NULL OR \"ParentCommentId\" <> \"Id\"");
                    table.ForeignKey(
                        name: "FK_TaskComments_TaskComments_TaskId_ParentCommentId_ParentIsRo~",
                        columns: x => new { x.TaskId, x.ParentCommentId, x.ParentIsRoot },
                        principalTable: "TaskComments",
                        principalColumns: new[] { "TaskId", "Id", "IsRoot" });
                    table.ForeignKey(
                        name: "FK_TaskComments_Tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaskComments_AuthorUserId",
                table: "TaskComments",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TaskComments_TaskId_CreatedAt_Id",
                table: "TaskComments",
                columns: new[] { "TaskId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_TaskComments_TaskId_ParentCommentId_ParentIsRoot",
                table: "TaskComments",
                columns: new[] { "TaskId", "ParentCommentId", "ParentIsRoot" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaskComments");
        }
    }
}
