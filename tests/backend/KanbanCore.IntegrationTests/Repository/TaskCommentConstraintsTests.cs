using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCommentConstraintsTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
    [Theory]
    [InlineData("other-task", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("other-project", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("nested", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("missing-parent", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("missing-task", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("self-parent", PostgresErrorCodes.CheckViolation)]
    [InlineData("blank", PostgresErrorCodes.CheckViolation)]
    [InlineData("too-long", PostgresErrorCodes.StringDataRightTruncation)]
    public async Task DatabaseRejectsInvalidComments_WithoutApplicationValidation(string scenario, string sqlState)
    {
        await using var db = CreateKanbanDbContext();
        var first = CreateTask(db, "First");
        var sameProject = new TaskItem(first.BoardId, first.ColumnId, first.StatusId, "Second task", 2, DateTime.UtcNow);
        var otherProject = CreateTask(db, "Other");
        db.Add(sameProject);
        await db.SaveChangesAsync();
        var root = new TaskComment(first.Id, "author", "Root");
        db.Add(root);
        await db.SaveChangesAsync();
        var reply = new TaskComment(first.Id, "member", "Reply", root);
        db.Add(reply);
        await db.SaveChangesAsync();
        var id = Guid.NewGuid();
        var taskId = first.Id;
        Guid? parentId = root.Id;
        var content = "Invalid comment";
        switch (scenario)
        {
            case "other-task": taskId = sameProject.Id; break;
            case "other-project": taskId = otherProject.Id; break;
            case "nested": parentId = reply.Id; break;
            case "missing-parent": parentId = Guid.NewGuid(); break;
            case "missing-task": taskId = Guid.NewGuid(); parentId = null; break;
            case "self-parent": parentId = id; break;
            case "blank": content = " \r\n\t "; break;
            case "too-long": content = new string('a', 4001); break;
        }
        var now = DateTime.UtcNow;
        var insert = async () => await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TaskComments" ("Id", "TaskId", "ParentCommentId", "AuthorUserId", "Content", "CreatedAt", "UpdatedAt")
            VALUES ({id}, {taskId}, {parentId}, {"author"}, {content}, {now}, {now})
            """);
        (await insert.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(sqlState);
        (await db.TaskComments.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task ParentDeleteIsRestricted_ButTaskDeleteCascadesEntireThread()
    {
        await using var db = CreateKanbanDbContext();
        var task = CreateTask(db, "Project");
        await db.SaveChangesAsync();
        var root = new TaskComment(task.Id, "author", "Root");
        db.Add(root);
        await db.SaveChangesAsync();
        var reply = new TaskComment(task.Id, "other", "Reply", root);
        db.Add(reply);
        await db.SaveChangesAsync();
        db.AddRange(new TaskCommentRevision(root), new TaskCommentRevision(reply));
        root.UpdateContent("Edited root");
        reply.UpdateContent("Edited reply");
        await db.SaveChangesAsync();
        var deleteParent = async () => await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"TaskComments\" WHERE \"Id\" = {root.Id}");
        (await deleteParent.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Tasks\" WHERE \"Id\" = {task.Id}");
        (await db.TaskComments.CountAsync()).Should().Be(0);
        (await db.TaskCommentRevisions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task MigrationCanRoundTrip_WithoutChangingExistingTasks()
    {
        await using var db = CreateKanbanDbContext();
        var task = CreateTask(db, "Project");
        await db.SaveChangesAsync();
        var root = new TaskComment(task.Id, "author", "Root before upgrade");
        db.Add(root);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var previousMigration = db.Database.GetMigrations().Reverse().Skip(1).First();
        var migrator = db.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(previousMigration);
            await migrator.MigrateAsync();
            db.Database.HasPendingModelChanges().Should().BeFalse();
            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            (await db.TaskItems.SingleAsync()).Id.Should().Be(task.Id);
            (await db.TaskComments.SingleAsync()).Content.Should().Be("Root before upgrade");
            db.Add(new TaskComment(task.Id, "other", "Reply after upgrade", root));
            await db.SaveChangesAsync();
            (await db.TaskComments.CountAsync()).Should().Be(2);
        }
        finally
        {
            await migrator.MigrateAsync();
        }
    }

    private static TaskItem CreateTask(KanbanCore.Infrastructure.Persistence.KanbanDbContext db, string name)
    {
        var project = new Project(name, "Comment constraint tests", "owner");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Backlog");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
        db.AddRange(project, board, task);
        return task;
    }
}
