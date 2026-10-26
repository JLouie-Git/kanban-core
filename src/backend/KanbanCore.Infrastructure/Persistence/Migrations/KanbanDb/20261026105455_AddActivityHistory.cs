using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    /// <inheritdoc />
    public partial class AddActivityHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Activities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    IsSignificantTaskActivity = table.Column<bool>(type: "boolean", nullable: false),
                    EntityType = table.Column<int>(type: "integer", nullable: false),
                    Entity = table.Column<string>(type: "jsonb", nullable: false),
                    EntityId = table.Column<string>(type: "text", nullable: false),
                    ActorUserId = table.Column<string>(type: "text", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Project = table.Column<string>(type: "jsonb", nullable: true),
                    Board = table.Column<string>(type: "jsonb", nullable: true),
                    Task = table.Column<string>(type: "jsonb", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    BoardId = table.Column<Guid>(type: "uuid", nullable: true),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: true),
                    FieldChanges = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Activities", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_BoardId_OccurredAt_Id",
                table: "Activities",
                columns: new[] { "BoardId", "OccurredAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_ProjectId_OccurredAt_Id",
                table: "Activities",
                columns: new[] { "ProjectId", "OccurredAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_Scope_EntityId_OccurredAt_Id",
                table: "Activities",
                columns: new[] { "Scope", "EntityId", "OccurredAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Activities_TaskId_OccurredAt_Id",
                table: "Activities",
                columns: new[] { "TaskId", "OccurredAt", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Activities");
        }
    }
}
