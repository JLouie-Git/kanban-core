using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCompletionConcurrencyTests : IntegrationTestBase
{
    public TaskCompletionConcurrencyTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TaskSave_ShouldWaitForStatusConfigurationAndUseCommittedCompletion(bool existingTask)
    {
        Guid statusId;
        Guid taskId;
        await using (var seed = CreateKanbanDbContext())
        {
            var project = new Project("Project", "Completion concurrency", "owner");
            var board = new Board(project.Id, "Board");
            var column = board.AddColumn("Tasks");
            var status = board.AddStatus("Open");
            var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
            seed.AddRange(project, board);
            if (existingTask) seed.Add(task);
            await seed.SaveChangesAsync();
            statusId = status.Id;
            taskId = task.Id;
        }

        // Explicit transactions use a context without automatic retries in this test.
        var options = new DbContextOptionsBuilder<KanbanDbContext>().UseNpgsql(ConnectionString).Options;
        await using var configurationDb = new KanbanDbContext(options);
        await using var taskDb = CreateKanbanDbContext();
        await using var identityDb = CreateAppDbContext();
        var statusForUpdate = await configurationDb.Statuses.SingleAsync(status => status.Id == statusId);
        TaskItem taskForUpdate;
        if (existingTask)
        {
            taskForUpdate = await taskDb.TaskItems.SingleAsync(task => task.Id == taskId);
            taskForUpdate.UpdateDetails("Edited task", null, null, statusId, taskForUpdate.DueDate);
        }
        else
        {
            var column = await taskDb.Columns.SingleAsync();
            taskForUpdate = new TaskItem(column.BoardId, column.Id, statusId, "New task", 1, DateTime.UtcNow);
            taskId = taskForUpdate.Id;
        }

        await using var transaction = await configurationDb.Database.BeginTransactionAsync();
        await configurationDb.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Statuses\" WHERE \"Id\" = {statusId} FOR UPDATE");
        var repository = new TaskRepository(taskDb, identityDb);
        Task<Status>? createTask = existingTask ? null : repository.AddAtOrderAsync(taskForUpdate, CancellationToken.None);
        var saveTask = existingTask ? repository.SaveChangesAsync(CancellationToken.None) : createTask!;
        await WaitForStatusLockAsync();
        statusForUpdate.SetOutcome(StatusOutcome.Completed);
        await new StatusRepository(configurationDb).SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync();

        if (existingTask)
        {
            var save = async () => await saveTask;
            await save.Should().ThrowAsync<ConcurrencyException>();
        }
        else
        {
            // A status changed after the serializable creation snapshot was taken.
            // Reject that attempt, then return the newly resolved status on retry.
            var create = async () => await saveTask;
            await create.Should().ThrowAsync<ConcurrencyException>();
            var assignedStatus = await repository.AddAtOrderAsync(taskForUpdate, CancellationToken.None);
            assignedStatus.Id.Should().Be(statusId);
            assignedStatus.Outcome.Should().Be(StatusOutcome.Completed);
            taskForUpdate.FinishedAt.Should().NotBeNull();
        }
        await using var verify = CreateKanbanDbContext();
        var persisted = await verify.TaskItems.Include(task => task.Status).SingleAsync(task => task.Id == taskId);
        persisted.Status.Outcome.Should().Be(StatusOutcome.Completed);
        persisted.FinishedAt.Should().NotBeNull();
        persisted.FinishedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        (await verify.Boards.SingleAsync()).FinishedAt.Should().NotBeNull();
        if (existingTask) persisted.Title.Should().Be("Task");
    }

    [Theory]
    [InlineData(StatusOutcome.None, StatusOutcome.Completed)]
    [InlineData(StatusOutcome.Completed, StatusOutcome.None)]
    [InlineData(StatusOutcome.Completed, StatusOutcome.Cancelled)]
    [InlineData(StatusOutcome.Cancelled, StatusOutcome.Rejected)]
    public async Task StatusSave_ShouldWaitForTaskWriteAndReevaluateCommittedTask(StatusOutcome previous, StatusOutcome next)
    {
        Guid boardId;
        Guid columnId;
        Guid statusId;
        await using (var seed = CreateKanbanDbContext())
        {
            var project = new Project("Project", "Task-first completion concurrency", "owner");
            var board = new Board(project.Id, "Board");
            var column = board.AddColumn("Tasks");
            var status = board.AddStatus("Status", previous);
            seed.AddRange(project, board);
            await seed.SaveChangesAsync();
            boardId = board.Id;
            columnId = column.Id;
            statusId = status.Id;
        }

        var options = new DbContextOptionsBuilder<KanbanDbContext>().UseNpgsql(ConnectionString).Options;
        await using var taskDb = new KanbanDbContext(options);
        await using var configurationDb = CreateKanbanDbContext();
        await using var identityDb = CreateAppDbContext();
        var statusForUpdate = await configurationDb.Statuses.SingleAsync(status => status.Id == statusId);
        statusForUpdate.SetOutcome(next);
        var task = new TaskItem(boardId, columnId, statusId, "Task", 1, DateTime.UtcNow);
        taskDb.Add(task);

        // Save the task while retaining its shared status lock until commit.
        await using var transaction = await taskDb.Database.BeginTransactionAsync();
        await new TaskRepository(taskDb, identityDb).SaveChangesAsync(CancellationToken.None);
        task.FinishedAt.HasValue.Should().Be(previous.IsTerminal());
        var beforeStatusChange = DateTime.UtcNow;
        var taskVersionBeforeStatusChange = task.Version;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var statusSave = new StatusRepository(configurationDb).SaveChangesAsync(timeout.Token);
        await WaitForStatusLockAsync("FOR UPDATE");
        statusSave.IsCompleted.Should().BeFalse();
        await transaction.CommitAsync();
        await statusSave;

        await using var verify = CreateKanbanDbContext();
        var persisted = await verify.TaskItems.Include(item => item.Status).SingleAsync(item => item.Id == task.Id);
        persisted.Status.Outcome.Should().Be(next);
        persisted.FinishedAt.HasValue.Should().Be(next.IsTerminal());
        persisted.Version.Should().NotBe(taskVersionBeforeStatusChange);
        (await verify.Boards.SingleAsync()).FinishedAt.HasValue.Should().Be(next.IsTerminal());
        if (persisted.FinishedAt.HasValue)
        {
            persisted.FinishedAt.Value.Kind.Should().Be(DateTimeKind.Utc);
            persisted.FinishedAt.Value.Should().BeOnOrAfter(beforeStatusChange);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentTaskCompletion_ShouldUseBothCommittedTaskStates(bool reopenSecondTask)
    {
        Guid boardId;
        Guid doneId;
        Guid openId;
        Guid firstId;
        Guid secondId;
        await using (var seed = CreateKanbanDbContext())
        {
            var project = new Project("Project", "Concurrent board completion", "owner");
            var board = new Board(project.Id, "Board");
            var column = board.AddColumn("Tasks");
            var open = board.AddStatus("Open");
            var done = board.AddStatus("Done", StatusOutcome.Completed);
            var first = new TaskItem(board.Id, column.Id, open.Id, "First", 1, DateTime.UtcNow);
            var second = new TaskItem(board.Id, column.Id, reopenSecondTask ? done.Id : open.Id, "Second", 2, DateTime.UtcNow);
            second.ApplyStatusOutcome(reopenSecondTask ? done : open, StatusOutcome.None);
            seed.AddRange(project, board, first, second);
            await seed.SaveChangesAsync();
            boardId = board.Id;
            doneId = done.Id;
            openId = open.Id;
            firstId = first.Id;
            secondId = second.Id;
        }

        var options = new DbContextOptionsBuilder<KanbanDbContext>().UseNpgsql(ConnectionString).Options;
        await using var firstDb = new KanbanDbContext(options);
        await using var secondDb = CreateKanbanDbContext();
        await using var identityDb = CreateAppDbContext();
        var firstTask = await firstDb.TaskItems.SingleAsync(task => task.Id == firstId);
        var secondTask = await secondDb.TaskItems.SingleAsync(task => task.Id == secondId);
        firstTask.UpdateDetails(firstTask.Title, null, null, doneId, firstTask.DueDate);
        secondTask.UpdateDetails(secondTask.Title, null, null, reopenSecondTask ? openId : doneId, secondTask.DueDate);

        await using var transaction = await firstDb.Database.BeginTransactionAsync();
        await new TaskRepository(firstDb, identityDb).SaveChangesAsync(CancellationToken.None);
        (await firstDb.Boards.SingleAsync()).FinishedAt.HasValue.Should().Be(reopenSecondTask);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var secondSave = new TaskRepository(secondDb, identityDb).SaveChangesAsync(timeout.Token);
        await WaitForStatusLockAsync("Boards");
        secondSave.IsCompleted.Should().BeFalse();
        await transaction.CommitAsync();
        await secondSave;

        await using var verify = CreateKanbanDbContext();
        var completedBoard = await verify.Boards.SingleAsync(board => board.Id == boardId);
        completedBoard.FinishedAt.HasValue.Should().Be(!reopenSecondTask);
        if (completedBoard.FinishedAt.HasValue)
            completedBoard.FinishedAt.Value.Kind.Should().Be(DateTimeKind.Utc);
        (await verify.TaskItems.CountAsync(task => task.FinishedAt != null)).Should().Be(reopenSecondTask ? 1 : 2);
    }

    private async Task WaitForStatusLockAsync(string lockClause = "FOR SHARE")
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            await using var command = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE @queryPattern)", connection);
            command.Parameters.AddWithValue("queryPattern", $"%{lockClause}%");
            if ((bool)(await command.ExecuteScalarAsync(timeout.Token))!) return;
            await Task.Delay(25, timeout.Token);
        }
    }
}
