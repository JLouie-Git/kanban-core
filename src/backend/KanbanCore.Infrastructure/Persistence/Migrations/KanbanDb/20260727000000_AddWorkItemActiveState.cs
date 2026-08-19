using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KanbanCore.Infrastructure.Persistence.Migrations.KanbanDb
{
    [DbContext(typeof(KanbanDbContext))]
    [Migration("20260727000000_AddWorkItemActiveState")]
    public partial class AddWorkItemActiveState : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>("IsActive", "Columns", "boolean", nullable: false, defaultValue: true);
            migrationBuilder.AddColumn<bool>("IsActive", "Statuses", "boolean", nullable: false, defaultValue: true);
            migrationBuilder.AddColumn<bool>("IsActive", "Tasks", "boolean", nullable: false, defaultValue: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn("IsActive", "Columns");
            migrationBuilder.DropColumn("IsActive", "Statuses");
            migrationBuilder.DropColumn("IsActive", "Tasks");
        }
    }
}
