using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCompletionConcurrencyTests(PostgresContainerFixture postgres) : IntegrationTestBase(postgres)
{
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
        statusForUpdate.SetCompletionState(true);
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
            assignedStatus.IsCompleted.Should().BeTrue();
            taskForUpdate.CompletedAt.Should().NotBeNull();
        }
        await using var verify = CreateKanbanDbContext();
        var persisted = await verify.TaskItems.Include(task => task.Status).SingleAsync(task => task.Id == taskId);
        persisted.Status.IsCompleted.Should().BeTrue();
        persisted.CompletedAt.Should().NotBeNull();
        persisted.CompletedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        if (existingTask) persisted.Title.Should().Be("Task");
    }

    private async Task WaitForStatusLockAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            await using var command = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%FOR SHARE%')", connection);
            if ((bool)(await command.ExecuteScalarAsync(timeout.Token))!) return;
            await Task.Delay(25, timeout.Token);
        }
    }
}
