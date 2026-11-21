using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCommentConstraintsTests : IntegrationTestBase
{
    public TaskCommentConstraintsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task ConcurrentCommentDeletes_OnlyOneSucceeds_AndHistoryIsRemovedAtomically()
    {
        await using var seed = CreateKanbanDbContext();
        var task = CreateTask(seed, "Concurrent comment deletion");
        var comment = new TaskComment(task.Id, "author", "Original");
        seed.Add(comment);
        await seed.SaveChangesAsync();
        seed.Add(new TaskCommentRevision(comment));
        comment.UpdateContent("Edited");
        await seed.SaveChangesAsync();

        await using var first = CreateKanbanDbContext();
        await using var second = CreateKanbanDbContext();
        first.Remove(await first.TaskComments.SingleAsync(c => c.Id == comment.Id));
        second.Remove(await second.TaskComments.SingleAsync(c => c.Id == comment.Id));

        async Task<bool> DeleteAsync(KanbanCore.Infrastructure.Persistence.KanbanDbContext db)
        {
            await using var identity = CreateAppDbContext();
            try
            {
                await new KanbanCore.Infrastructure.Repositories.TaskCommentRepository(db, identity).SaveChangesAsync(default);
                return true;
            }
            catch (KanbanCore.Application.Common.Exceptions.NotFoundException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(DeleteAsync(first), DeleteAsync(second));
        results.Should().ContainSingle(succeeded => succeeded).And.ContainSingle(succeeded => !succeeded);
        await using var verify = CreateKanbanDbContext();
        (await verify.TaskComments.AnyAsync()).Should().BeFalse();
        (await verify.TaskCommentRevisions.AnyAsync()).Should().BeFalse();
        (await verify.TaskItems.SingleAsync()).Id.Should().Be(task.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentTaskDeletionAndCommentCreation_OnlyOneCanCommit(bool commentFirst)
    {
        await using var seed = CreateKanbanDbContext();
        var task = CreateTask(seed, "Concurrent deletion");
        task.SetActiveState(false);
        await seed.SaveChangesAsync();

        // Bypass application validation to exercise the database's final protection.
        await using var first = new NpgsqlConnection(ConnectionString);
        await using var second = new NpgsqlConnection(ConnectionString);
        await first.OpenAsync();
        await second.OpenAsync();
        await using var transaction = await first.BeginTransactionAsync();
        const string insertSql = """
            INSERT INTO "TaskComments" ("Id", "TaskId", "AuthorUserId", "Content", "CreatedAt", "UpdatedAt")
            VALUES (@id, @taskId, 'author', 'Concurrent decision', now(), now())
            """;
        const string deleteSql = """DELETE FROM "Tasks" WHERE "Id" = @taskId""";
        await using var firstCommand = new NpgsqlCommand(commentFirst ? insertSql : deleteSql, first, transaction);
        firstCommand.Parameters.AddWithValue("id", Guid.NewGuid());
        firstCommand.Parameters.AddWithValue("taskId", task.Id);
        await firstCommand.ExecuteNonQueryAsync();
        await using var secondCommand = new NpgsqlCommand(commentFirst ? deleteSql : insertSql, second);
        secondCommand.Parameters.AddWithValue("id", Guid.NewGuid());
        secondCommand.Parameters.AddWithValue("taskId", task.Id);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var competingWrite = secondCommand.ExecuteNonQueryAsync(timeout.Token);

        await using var monitor = new NpgsqlConnection(ConnectionString);
        await monitor.OpenAsync();
        await using var blocked = new NpgsqlCommand("SELECT cardinality(pg_blocking_pids(@pid)) > 0", monitor);
        blocked.Parameters.AddWithValue("pid", second.ProcessID);
        while (!(bool)(await blocked.ExecuteScalarAsync(timeout.Token))!)
            await Task.Delay(25, timeout.Token);
        competingWrite.IsCompleted.Should().BeFalse();
        await transaction.CommitAsync();
        var completeWrite = async () => await competingWrite;
        (await completeWrite.Should().ThrowAsync<PostgresException>()).Which.SqlState
            .Should().Be(PostgresErrorCodes.ForeignKeyViolation);

        await using var verify = CreateKanbanDbContext();
        (await verify.TaskItems.AnyAsync(t => t.Id == task.Id)).Should().Be(commentFirst);
        (await verify.TaskComments.CountAsync()).Should().Be(commentFirst ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteAfterCommentWasLoaded_RejectsPendingEditOrDeleteWithoutRecreatingHistory(bool deleting)
    {
        await using var first = CreateKanbanDbContext();
        var task = CreateTask(first, "Delete race");
        var comment = new TaskComment(task.Id, "author", "Original");
        first.Add(comment);
        await first.SaveChangesAsync();
        await using var second = CreateKanbanDbContext();
        var stale = await second.TaskComments.SingleAsync(c => c.Id == comment.Id);
        if (deleting)
            second.Remove(stale);
        else
        {
            second.Add(new TaskCommentRevision(stale));
            stale.UpdateContent("Unsaved edit");
        }
        first.Remove(comment);
        await first.SaveChangesAsync();
        await using var identity = CreateAppDbContext();
        var save = async () => await new KanbanCore.Infrastructure.Repositories.TaskCommentRepository(second, identity).SaveChangesAsync(default);
        (await save.Should().ThrowAsync<KanbanCore.Application.Common.Exceptions.NotFoundException>())
            .Which.Message.Should().Contain("Comment was deleted");
        await using var verify = CreateKanbanDbContext();
        (await verify.TaskComments.AnyAsync()).Should().BeFalse();
        (await verify.TaskCommentRevisions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task RevisionInsertFailure_RollsBackCommentUpdate()
    {
        await using var db = CreateKanbanDbContext();
        var task = CreateTask(db, "Atomic edit");
        var comment = new TaskComment(task.Id, "author", "Original");
        db.Add(comment);
        await db.SaveChangesAsync();
        comment.UpdateContent("Must roll back");
        // A revision whose comment is missing forces the insert to fail inside SaveChanges.
        db.Add(new TaskCommentRevision(new TaskComment(task.Id, "author", "Missing comment")));
        await using var identity = CreateAppDbContext();
        var save = async () => await new KanbanCore.Infrastructure.Repositories.TaskCommentRepository(db, identity).SaveChangesAsync(default);
        await save.Should().ThrowAsync<KanbanCore.Application.Common.Exceptions.ConflictException>();
        await using var verify = CreateKanbanDbContext();
        (await verify.TaskComments.SingleAsync()).Content.Should().Be("Original");
        (await verify.TaskCommentRevisions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task MetadataMigration_PreservesExistingRevisionsAndContinuesNumbering()
    {
        await using var db = CreateKanbanDbContext();
        var task = CreateTask(db, "Upgrade history");
        var comment = new TaskComment(task.Id, "author", "Current");
        db.Add(comment);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var migrator = db.GetService<IMigrator>();
        const string previousMigration = "20261021054349_AddTaskCommentRevisionsAndPagination";
        try
        {
            await migrator.MigrateAsync(previousMigration);
            var replacedAt = DateTime.UtcNow.AddMinutes(-5);
            foreach (var content in new[] { "Original", "Second" })
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "TaskCommentRevisions" ("Id", "CommentId", "Content", "ReplacedAt")
                    VALUES ({Guid.NewGuid()}, {comment.Id}, {content}, {replacedAt})
                    """);
                replacedAt = replacedAt.AddMinutes(1);
            }
            await migrator.MigrateAsync();
            var revisions = await db.TaskCommentRevisions.OrderBy(r => r.RevisionNumber).ToListAsync();
            revisions.Select(r => r.Content).Should().Equal("Original", "Second");
            revisions.Select(r => r.RevisionNumber).Should().Equal(1, 2);
            revisions.Should().OnlyContain(r => r.EditorUserId == "author");
            var current = await db.TaskComments.SingleAsync();
            current.RevisionCount.Should().Be(2);
            var revision = new TaskCommentRevision(current);
            revision.RevisionNumber.Should().Be(3);
            db.Add(revision);
            current.UpdateContent("After upgrade");
            await db.SaveChangesAsync();
            db.Database.HasPendingModelChanges().Should().BeFalse();
        }
        finally
        {
            await migrator.MigrateAsync();
        }
    }

    [Fact]
    public async Task ConcurrentEdits_SaveExactlyOneCommentAndRevision()
    {
        await using var seed = CreateKanbanDbContext();
        var task = CreateTask(seed, "Concurrent edits");
        var comment = new TaskComment(task.Id, "author", "Original");
        seed.Add(comment);
        await seed.SaveChangesAsync();
        await using var first = CreateKanbanDbContext();
        await using var second = CreateKanbanDbContext();
        var firstComment = await first.TaskComments.SingleAsync(c => c.Id == comment.Id);
        var secondComment = await second.TaskComments.SingleAsync(c => c.Id == comment.Id);
        first.Add(new TaskCommentRevision(firstComment));
        firstComment.UpdateContent("First");
        second.Add(new TaskCommentRevision(secondComment));
        secondComment.UpdateContent("Second");

        async Task<bool> SaveAsync(KanbanCore.Infrastructure.Persistence.KanbanDbContext db)
        {
            try
            {
                await using var identity = CreateAppDbContext();
                await new KanbanCore.Infrastructure.Repositories.TaskCommentRepository(db, identity).SaveChangesAsync(default);
                return true;
            }
            catch (KanbanCore.Application.Common.Exceptions.ConcurrencyException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(SaveAsync(first), SaveAsync(second));
        results.Should().ContainSingle(r => r).And.ContainSingle(r => !r);
        await using var verify = CreateKanbanDbContext();
        var saved = await verify.TaskComments.SingleAsync(c => c.Id == comment.Id);
        saved.Content.Should().Be(results[0] ? "First" : "Second");
        saved.RevisionCount.Should().Be(1);
        (await verify.TaskCommentRevisions.ToListAsync()).Should().ContainSingle()
            .Which.Content.Should().Be("Original");
    }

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
    public async Task ParentAndTaskDeletionAreRestricted_UntilCommentsAreRemoved()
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
        var deleteTask = async () => await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"Tasks\" WHERE \"Id\" = {task.Id}");
        (await deleteTask.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("FK_TaskComments_Tasks_TaskId");
        (await db.TaskComments.CountAsync()).Should().Be(2);
        (await db.TaskCommentRevisions.CountAsync()).Should().Be(2);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"TaskComments\" WHERE \"Id\" = {reply.Id}");
        (await deleteTask.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"TaskComments\" WHERE \"Id\" = {root.Id}");
        await deleteTask();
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
