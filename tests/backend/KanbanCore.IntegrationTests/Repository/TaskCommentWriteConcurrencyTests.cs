using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Me.ChangeEmail;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Application.Features.Me.GetMyProfile;
using KanbanCore.Application.Features.Me.Update;
using KanbanCore.Application.Features.TaskComments;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Delete;
using KanbanCore.Application.Features.TaskComments.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class TaskCommentWriteConcurrencyTests : IntegrationTestBase
{
    public TaskCommentWriteConcurrencyTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    public static IEnumerable<object[]> WriteAndStateCases()
    {
        foreach (var operation in new[] { "create", "reply", "update", "delete" }) {
            foreach (var state in new[] { "project", "board", "task", "membership" })
                yield return [operation, state];
        }
    }

    public static IEnumerable<object[]> WriteAndCommitCases()
    {
        foreach (var operation in new[] { "create", "reply", "update", "unchanged", "delete" }) {
            foreach (var commitSucceeded in new[] { false, true })
                yield return [operation, commitSucceeded];
        }
    }

    [Theory]
    [MemberData(nameof(WriteAndStateCases))]
    public async Task CommentWriteFirst_HoldsAccessAndActivationStateUntilCommit(string operation, string state)
    {
        var seed = await SeedAsync();
        var pause = new PauseBeforeSave();
        await using var db = CreateWriteContext(pause);
        await using var identity = CreateAppDbContext();
        var notifier = new CommentNotifier();
        using var services = CreateServices(db, identity, notifier);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var write = WriteAsync(services, seed, operation, timeout.Token);
        await using var competing = new NpgsqlConnection(ConnectionString);
        await competing.OpenAsync(timeout.Token);
        await using var command = StateChangeCommand(competing, seed, state);
        Task<int>? stateChange = null;

        try {
            await pause.Arrived.Task.WaitAsync(timeout.Token);
            stateChange = command.ExecuteNonQueryAsync(timeout.Token);
            await WaitForBlockedOrCompletedAsync(competing.ProcessID, stateChange, timeout.Token);
            stateChange.IsCompleted.Should().BeFalse("the comment transaction must keep its write context stable");
        } finally {
            pause.Continue.TrySetResult();
            await write.WaitAsync(timeout.Token);
            if (stateChange is not null)
                await stateChange;
        }

        await AssertSuccessfulWriteAsync(seed, operation, notifier);
        await AssertStateChangedAsync(seed, state);
    }

    [Theory]
    [MemberData(nameof(WriteAndStateCases))]
    public async Task StateChangeFirst_RetriesAccessChecksAndRejectsCommentWrite(string operation, string state)
    {
        var seed = await SeedAsync();
        await using var competing = new NpgsqlConnection(ConnectionString);
        await competing.OpenAsync();
        await using var transaction = await competing.BeginTransactionAsync();
        await using var command = StateChangeCommand(competing, seed, state, transaction);
        await command.ExecuteNonQueryAsync();
        await using var db = CreateWriteContext();
        await db.Database.OpenConnectionAsync();
        await using var identity = CreateAppDbContext();
        var notifier = new CommentNotifier();
        using var services = CreateServices(db, identity, notifier);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var write = WriteAsync(services, seed, operation, timeout.Token);

        try {
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            await WaitForBlockedOrCompletedAsync(connection.ProcessID, write, timeout.Token);
            write.IsCompleted.Should().BeFalse("the earlier state change owns the row lock");
        } finally {
            await transaction.CommitAsync(timeout.Token);
        }

        Func<Task> finishWrite = () => write;
        if (state == "membership")
            await finishWrite.Should().ThrowAsync<NotFoundException>();
        else
            await finishWrite.Should().ThrowAsync<ConflictException>();

        await using var observer = CreateKanbanDbContext();
        (await observer.TaskComments.SingleAsync()).Content.Should().Be("Original");
        (await observer.TaskCommentRevisions.CountAsync()).Should().Be(0);
        (await observer.Activities.CountAsync()).Should().Be(0);
        notifier.Notifications.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(WriteAndCommitCases))]
    public async Task UncertainCommit_DoesNotDuplicateCommentsRevisionsOrActivity(string operation, bool commitSucceeded)
    {
        var seed = await SeedAsync();
        var failure = new UncertainCommit(commitSucceeded);
        await using var db = CreateWriteContext(failure);
        await using var identity = CreateAppDbContext();
        var notifier = new CommentNotifier();
        using var services = CreateServices(db, identity, notifier);

        await WriteAsync(services, seed, operation, CancellationToken.None);

        failure.FaultInjected.Should().BeTrue();
        await AssertSuccessfulWriteAsync(seed, operation, notifier);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("reply")]
    [InlineData("update")]
    [InlineData("unchanged")]
    [InlineData("delete")]
    public async Task LostCommitAcknowledgement_AfterMembershipRemoval_VerifiesCommittedWrite(string operation)
    {
        var seed = await SeedAsync();
        var failure = new UncertainCommit(true, afterCommit: async () => {
            await using var competing = CreateKanbanDbContext();
            await competing.ProjectMembers.Where(member => member.ProjectId == seed.ProjectId && member.UserId == "author")
                .ExecuteUpdateAsync(setters => setters.SetProperty(member => member.IsActive, false));
        });
        await using var db = CreateWriteContext(failure);
        await using var identity = CreateAppDbContext();
        var notifier = new CommentNotifier();
        using var services = CreateServices(db, identity, notifier);

        await WriteAsync(services, seed, operation, CancellationToken.None);

        failure.FaultInjected.Should().BeTrue();
        await AssertSuccessfulWriteAsync(seed, operation, notifier);
        await AssertStateChangedAsync(seed, "membership");
    }

    [Theory]
    [InlineData("create")]
    [InlineData("reply")]
    [InlineData("update")]
    [InlineData("delete")]
    public async Task RetryAfterRollback_RechecksChangedWritePermissions(string operation)
    {
        var seed = await SeedAsync();
        var failure = new UncertainCommit(false, async () => {
            await using var competing = CreateKanbanDbContext();
            await competing.ProjectMembers.Where(member => member.ProjectId == seed.ProjectId && member.UserId == "author")
                .ExecuteUpdateAsync(setters => setters.SetProperty(member => member.IsActive, false));
        });
        await using var db = CreateWriteContext(failure);
        await using var identity = CreateAppDbContext();
        var notifier = new CommentNotifier();
        using var services = CreateServices(db, identity, notifier);

        var write = () => WriteAsync(services, seed, operation, CancellationToken.None);
        await write.Should().ThrowAsync<NotFoundException>();

        await using var observer = CreateKanbanDbContext();
        (await observer.TaskComments.SingleAsync()).Content.Should().Be("Original");
        (await observer.TaskCommentRevisions.CountAsync()).Should().Be(0);
        (await observer.Activities.CountAsync()).Should().Be(0);
        notifier.Notifications.Should().BeEmpty();
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task CancelledCommentWrite_ReleasesLocksWithoutSavingChanges()
    {
        var seed = await SeedAsync();
        var pause = new PauseBeforeSave();
        await using var db = CreateWriteContext(pause);
        await using var identity = CreateAppDbContext();
        var notifier = new CommentNotifier();
        using var services = CreateServices(db, identity, notifier);
        using var cancellation = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var write = WriteAsync(services, seed, "update", cancellation.Token);
        await using var competing = new NpgsqlConnection(ConnectionString);
        await competing.OpenAsync(timeout.Token);
        await using var command = StateChangeCommand(competing, seed, "task");
        Task<int>? stateChange = null;

        try {
            await pause.Arrived.Task.WaitAsync(timeout.Token);
            stateChange = command.ExecuteNonQueryAsync(timeout.Token);
            await WaitForBlockedOrCompletedAsync(competing.ProcessID, stateChange, timeout.Token);
            stateChange.IsCompleted.Should().BeFalse();
        } finally {
            cancellation.Cancel();
            Func<Task> finishWrite = () => write;
            await finishWrite.Should().ThrowAsync<OperationCanceledException>();
            if (stateChange is not null)
                await stateChange;
        }

        await using var observer = CreateKanbanDbContext();
        (await observer.TaskComments.SingleAsync()).Content.Should().Be("Original");
        (await observer.TaskCommentRevisions.CountAsync()).Should().Be(0);
        (await observer.Activities.CountAsync()).Should().Be(0);
        notifier.Notifications.Should().BeEmpty();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await AssertStateChangedAsync(seed, "task");
    }

    [Fact]
    public async Task WriteLocks_RejectUnownedTransactions()
    {
        var seed = await SeedAsync();
        await using var db = CreateWriteContext();
        await using var identity = CreateAppDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var repository = new TaskCommentRepository(db, identity);

        var acquireLocks = () => repository.LockWriteContextAsync(seed.ProjectId, seed.BoardId, seed.TaskId, "author", default);
        await acquireLocks.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Comment write locks require a transaction owned by the Kanban unit of work.");
        db.Database.CurrentTransaction.Should().BeSameAs(transaction);
    }

    private KanbanDbContext CreateWriteContext(params IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(interceptors).Options);

    private static ServiceProvider CreateServices(KanbanDbContext db, AppDbContext identity, CommentNotifier notifier)
    {
        var services = new ServiceCollection();
        services.AddApplication();
        services.AddSingleton<ICurrentUser>(new CurrentUser());
        services.AddSingleton<IBoardRepository>(new BoardRepository(db));
        services.AddSingleton<ITaskRepository>(new TaskRepository(db, identity));
        services.AddSingleton<ITaskCommentRepository>(new TaskCommentRepository(db, identity));
        services.AddSingleton<IKanbanUnitOfWork>(new KanbanUnitOfWork(db));
        services.AddSingleton<IActivityRepository>(new ActivityRepository(db));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IBoardChangeNotifier>(notifier);
        services.AddSingleton<IUserProfileService>(new AuthorProfile());
        return services.BuildServiceProvider();
    }

    private async Task<WriteSeed> SeedAsync()
    {
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Description", "owner");
        project.AddMember("author");
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));
        var comment = new TaskComment(task.Id, "author", "Original");
        db.AddRange(project, board, task, comment);
        await db.SaveChangesAsync();
        return new(project.Id, board.Id, task.Id, comment.Id, comment.Version);
    }

    private static async Task WriteAsync(IServiceProvider services, WriteSeed seed, string operation, CancellationToken ct)
    {
        switch (operation) {
            case "create":
            case "reply":
                await services.GetRequiredService<CreateTaskCommentHandler>().HandleAsync(seed.BoardId, seed.TaskId,
                    new CreateTaskCommentRequest("New comment", operation == "reply" ? seed.CommentId : null), ct);
                break;
            case "update":
            case "unchanged":
                await services.GetRequiredService<UpdateTaskCommentHandler>().HandleAsync(seed.BoardId, seed.TaskId, seed.CommentId,
                    new UpdateTaskCommentRequest(operation == "unchanged" ? "Original" : "Edited", seed.Version), ct);
                break;
            case "delete":
                await services.GetRequiredService<DeleteTaskCommentHandler>().HandleAsync(seed.BoardId, seed.TaskId, seed.CommentId, seed.Version, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    private static NpgsqlCommand StateChangeCommand(NpgsqlConnection connection, WriteSeed seed, string state,
        NpgsqlTransaction? transaction = null)
    {
        var sql = state switch {
            "project" => "UPDATE \"Projects\" SET \"IsActive\" = false WHERE \"Id\" = @id",
            "board" => "UPDATE \"Boards\" SET \"IsActive\" = false WHERE \"Id\" = @id",
            "task" => "UPDATE \"Tasks\" SET \"IsActive\" = false WHERE \"Id\" = @id",
            "membership" => "UPDATE \"ProjectMembers\" SET \"IsActive\" = false WHERE \"ProjectId\" = @id AND \"UserId\" = 'author'",
            _ => throw new ArgumentOutOfRangeException(nameof(state))
        };
        var id = state switch {
            "project" or "membership" => seed.ProjectId,
            "board" => seed.BoardId,
            _ => seed.TaskId
        };
        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        return command;
    }

    private async Task WaitForBlockedOrCompletedAsync(int processId, Task pending, CancellationToken ct)
    {
        await using var monitor = new NpgsqlConnection(ConnectionString);
        await monitor.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT cardinality(pg_blocking_pids(@pid)) > 0", monitor);
        command.Parameters.AddWithValue("pid", processId);
        while (!pending.IsCompleted && !(bool)(await command.ExecuteScalarAsync(ct))!)
            await Task.Delay(25, ct);
    }

    private async Task AssertSuccessfulWriteAsync(WriteSeed seed, string operation, CommentNotifier notifier)
    {
        await using var observer = CreateKanbanDbContext();
        var comments = await observer.TaskComments.AsNoTracking().ToListAsync();
        var expectedCommentCount = operation switch {
            "create" or "reply" => 2,
            "delete" => 0,
            _ => 1
        };
        comments.Should().HaveCount(expectedCommentCount);
        if (operation == "update") comments.Single().Content.Should().Be("Edited");
        if (operation == "reply") comments.Should().ContainSingle(comment => comment.ParentCommentId == seed.CommentId);
        var revisions = await observer.TaskCommentRevisions.ToListAsync();
        revisions.Should().HaveCount(operation is "update" or "unchanged" ? 1 : 0);
        if (revisions.Count > 0) {
            revisions.Single().Content.Should().Be("Original");
            revisions.Single().RevisionNumber.Should().Be(1);
        }
        (await observer.Activities.CountAsync()).Should().Be(operation == "unchanged" ? 0 : 1);
        notifier.Notifications.Should().ContainSingle();
    }

    private async Task AssertStateChangedAsync(WriteSeed seed, string state)
    {
        await using var observer = CreateKanbanDbContext();
        var active = state switch {
            "project" => await observer.Projects.Where(project => project.Id == seed.ProjectId).Select(project => project.IsActive).SingleAsync(),
            "board" => await observer.Boards.Where(board => board.Id == seed.BoardId).Select(board => board.IsActive).SingleAsync(),
            "task" => await observer.TaskItems.Where(task => task.Id == seed.TaskId).Select(task => task.IsActive).SingleAsync(),
            _ => await observer.ProjectMembers.Where(member => member.ProjectId == seed.ProjectId && member.UserId == "author")
                .Select(member => member.IsActive).SingleAsync()
        };
        active.Should().BeFalse();
    }

    private sealed record WriteSeed(Guid ProjectId, Guid BoardId, Guid TaskId, Guid CommentId, uint Version);

    private sealed class CurrentUser : ICurrentUser
    {
        public string UserId => "author";
    }

    private sealed class AuthorProfile : IUserProfileService
    {
        public Task<GetMyProfileResponse> GetByIdAsync(string userId, CancellationToken ct)
            => Task.FromResult(new GetMyProfileResponse("author@example.test", "author", "Author", null, "version", DateTime.UtcNow, DateTime.UtcNow));

        public Task UpdateProfileByIdAsync(UpdateMyProfileRequest request, string userId, CancellationToken ct) => throw new NotSupportedException();
        public Task ChangeMyPasswordAsync(ChangeMyPasswordRequest request, string userId, CancellationToken ct) => throw new NotSupportedException();
        public Task ChangeMyEmailAsync(ChangeMyEmailRequest request, string userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IList<string>> GetUserRolesAsync(string userId) => throw new NotSupportedException();
    }

    private sealed class CommentNotifier : IBoardChangeNotifier
    {
        public List<TaskCommentsChanged> Notifications { get; } = [];

        public Task NotifyAsync(TaskCommentsChanged notification, CancellationToken ct = default)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }

        public Task NotifyAsync(KanbanCore.Application.Features.Boards.BoardResourceChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Columns.BoardColumnsChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Statuses.BoardStatusesChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
        public Task NotifyAsync(KanbanCore.Application.Features.Tasks.BoardTasksChanged notification, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class PauseBeforeSave : SaveChangesInterceptor
    {
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Arrived.TrySetResult();
            await Continue.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private sealed class UncertainCommit : DbTransactionInterceptor
    {
        private readonly bool _commitSucceeded;
        private readonly Func<Task>? _afterRollback;
        private readonly Func<Task>? _afterCommit;

        public UncertainCommit(bool commitSucceeded, Func<Task>? afterRollback = null, Func<Task>? afterCommit = null)
        {
            _commitSucceeded = commitSucceeded;
            _afterRollback = afterRollback;
            _afterCommit = afterCommit;
        }

        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && !_commitSucceeded) {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                if (_afterRollback is not null) await _afterRollback();
                throw new NpgsqlException("Simulated failed commit.", new IOException());
            }
            return result;
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!FaultInjected && _commitSucceeded) {
                FaultInjected = true;
                if (_afterCommit is not null) await _afterCommit();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }
}
