using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Update;
using KanbanCore.Application.Features.TaskComments.Get;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Position;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Domain.Enums;
using System.Net;
using System.Net.WebSockets;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Api.Realtime;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Reorder;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Statuses.ActiveState;
using KanbanCore.Application.Features.Columns.GetList;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Features.Columns.ActiveState;
using KanbanCore.Application.Features.Columns.Reorder;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class RealtimeEndpointsTests : ApiEndpointTestBase
{
    public RealtimeEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData("move")]
    [InlineData("reorder")]
    [InlineData("move-and-reorder")]
    [InlineData("status")]
    [InlineData("concurrent-move")]
    public async Task TaskWorkflow_ConnectedSessionsReconcilePersistedOrderingAndStatus(string operation)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var firstClient = CreateClient(factory);
        using var secondClient = CreateClient(factory);
        var owner = await RegisterAsync(firstClient);
        Authenticate(firstClient, owner.Token);
        Authenticate(secondClient, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(firstClient, "/api/projects", new CreateProjectRequest("Workflow", "Sync"));
        var board = await CreateBoard(firstClient, project.Id, "Board");
        var otherBoard = await CreateBoard(firstClient, project.Id, "Other board");
        var source = await PostJsonAsync<CreateColumnResponse>(firstClient, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Source"));
        var target = await PostJsonAsync<CreateColumnResponse>(firstClient, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Target"));
        var open = await PostJsonAsync<CreateStatusResponse>(firstClient, $"/api/boards/{board.Id}/statuses", new CreateStatusRequest("Open"));
        var done = await PostJsonAsync<CreateStatusResponse>(firstClient, $"/api/boards/{board.Id}/statuses", new CreateStatusRequest("Done"));
        using var firstSocket = await HubSocket.Connect(factory.Server, owner.Token, true);
        using var secondSocket = await HubSocket.Connect(factory.Server, owner.Token, false);
        using var unrelated = await HubSocket.Connect(factory.Server, owner.Token, true);
        await firstSocket.Invoke("JoinBoard", board.Id);
        await secondSocket.Invoke("JoinBoard", board.Id);
        await unrelated.Invoke("JoinBoard", otherBoard.Id);
        var endpoint = $"/api/boards/{board.Id}/tasks";
        var dueDate = DateTime.UtcNow.Date.AddDays(1);
        var count = 0;
        async Task<CreateTaskResponse> CreateTask(Guid columnId, string title, int order)
        {
            var task = await PostJsonAsync<CreateTaskResponse>(firstClient, endpoint,
                new CreateTaskRequest(columnId, title, null, null, order, open.Id, dueDate));
            count++;
            foreach (var socket in new[] { firstSocket, secondSocket }) await socket.WaitForTaskNotifications(count);
            return task;
        }
        var moved = await CreateTask(source.Id, "Moved task", 1);
        var sourceSibling = await CreateTask(source.Id, "Source sibling", 2);
        var targetFirst = await CreateTask(target.Id, "Target first", 1);
        var targetSecond = await CreateTask(target.Id, "Target second", 2);
        var taskEndpoint = $"{endpoint}/{moved.Id}";
        var original = await GetJsonAsync<GetTaskDetailsResponse>(firstClient, taskEndpoint);
        var expectedColumn = operation is "status" or "reorder" ? source.Id : target.Id;
        var expectedOrder = operation is "reorder" or "move-and-reorder" ? 2 : 1;
        if (operation == "status")
        {
            using var response = await firstClient.PutAsJsonAsync(taskEndpoint,
                new UpdateTaskRequest(original.Title, null, null, done.Id, dueDate, original.Version));
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        else if (operation == "concurrent-move")
        {
            // Both connected sessions submit the same original xmin; only one may persist.
            var responses = await Task.WhenAll(
                firstClient.PatchAsJsonAsync($"{taskEndpoint}/position", new UpdateTaskPositionRequest(target.Id, 1, original.Version)),
                secondClient.PatchAsJsonAsync($"{taskEndpoint}/position", new UpdateTaskPositionRequest(target.Id, 2, original.Version)));
            try
            {
                responses.Select(response => response.StatusCode).Should().BeEquivalentTo(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
                expectedOrder = responses[0].IsSuccessStatusCode ? 1 : 2;
            }
            finally { foreach (var response in responses) response.Dispose(); }
        }
        else
        {
            using var response = await firstClient.PatchAsJsonAsync($"{taskEndpoint}/position",
                new UpdateTaskPositionRequest(expectedColumn, expectedOrder, original.Version));
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        foreach (var socket in new[] { firstSocket, secondSocket })
        {
            await socket.WaitForTaskNotifications(5);
            var hint = socket.TaskNotifications[^1];
            hint.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo("projectId", "boardId", "taskId", "reason");
            hint.GetProperty("boardId").GetGuid().Should().Be(board.Id);
            hint.GetProperty("taskId").GetGuid().Should().Be(moved.Id);
            hint.GetProperty("reason").GetString().Should().Be(operation == "status" ? "updated" : "moved");
        }
        var persisted = await GetJsonAsync<GetTaskDetailsResponse>(firstClient, taskEndpoint);
        persisted.ColumnId.Should().Be(expectedColumn);
        persisted.Order.Should().Be(expectedOrder);
        persisted.StatusId.Should().Be(operation == "status" ? done.Id : open.Id);
        persisted.Version.Should().NotBe(original.Version);
        (await GetJsonAsync<GetTaskDetailsResponse>(secondClient, taskEndpoint)).Should().Be(persisted);
        foreach (var columnId in new[] { source.Id, target.Id })
        {
            var list = await GetJsonAsync<List<GetTaskListItemResponse>>(firstClient, $"{endpoint}?columnId={columnId}");
            list.Select(task => task.Order).Should().Equal(Enumerable.Range(1, list.Count));
            (await GetJsonAsync<List<GetTaskListItemResponse>>(secondClient, $"{endpoint}?columnId={columnId}")).Should().Equal(list);
            var expectedIds = columnId == source.Id
                ? (expectedColumn == source.Id ? new[] { moved.Id, sourceSibling.Id } : new[] { sourceSibling.Id })
                : (expectedColumn == target.Id ? new[] { moved.Id, targetFirst.Id, targetSecond.Id } : new[] { targetFirst.Id, targetSecond.Id });
            list.Select(task => task.Id).Should().BeEquivalentTo(expectedIds);
        }
        // "Done" is a user-defined status name; current completion rules remain date-based.
        var summaryEndpoint = $"/api/projects/{project.Id}/boards/{board.Id}/workspace-summary";
        var summary = await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(firstClient, summaryEndpoint);
        summary.Status.Should().Be(BoardStatus.Ongoing);
        (await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(secondClient, summaryEndpoint)).Should().Be(summary);
        foreach (var socket in new[] { firstSocket, secondSocket, unrelated }) await socket.Barrier();
        firstSocket.TaskNotifications.Should().HaveCount(5);
        secondSocket.TaskNotifications.Should().HaveCount(5);
        unrelated.TaskNotifications.Should().BeEmpty();
    }

    [Fact]
    public async Task CommentMutations_NotifySameBoardSessionsIncludingSender_AndReconcileThroughRest()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var outsider = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        Authenticate(outsider, (await RegisterAsync(outsider)).Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Comments", "Realtime"));
        var board = await CreateBoard(client, project.Id, "Board");
        var otherBoard = await CreateBoard(client, project.Id, "Other board");
        var column = await PostJsonAsync<CreateColumnResponse>(client, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Backlog"));
        var status = await PostJsonAsync<CreateStatusResponse>(client, $"/api/boards/{board.Id}/statuses", new CreateStatusRequest("Open"));
        var task = await PostJsonAsync<CreateTaskResponse>(client, $"/api/boards/{board.Id}/tasks",
            new CreateTaskRequest(column.Id, "Task", null, null, 1, status.Id, DateTime.UtcNow.Date.AddDays(1)));
        using var origin = await HubSocket.Connect(factory.Server, owner.Token, true);
        using var second = await HubSocket.Connect(factory.Server, owner.Token, false);
        using var unrelated = await HubSocket.Connect(factory.Server, owner.Token, true);
        await origin.Invoke("JoinBoard", board.Id);
        await second.Invoke("JoinBoard", board.Id);
        await unrelated.Invoke("JoinBoard", otherBoard.Id);
        var endpoint = $"/api/boards/{board.Id}/tasks/{task.Id}/comments";
        var count = 0;
        async Task AssertHint(string reason)
        {
            count++;
            foreach (var socket in new[] { origin, second })
            {
                await socket.WaitForCommentNotifications(count);
                await socket.Barrier();
                socket.CommentNotifications.Should().HaveCount(count);
                var hint = socket.CommentNotifications[^1];
                hint.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("projectId", "boardId", "taskId", "reason");
                hint.GetProperty("projectId").GetGuid().Should().Be(project.Id);
                hint.GetProperty("boardId").GetGuid().Should().Be(board.Id);
                hint.GetProperty("taskId").GetGuid().Should().Be(task.Id);
                hint.GetProperty("reason").GetString().Should().Be(reason);
                socket.TaskNotifications.Should().BeEmpty();
            }
            await unrelated.Barrier();
            unrelated.CommentNotifications.Should().BeEmpty();
        }
        var root = await PostJsonAsync<TaskCommentResponse>(client, endpoint, new CreateTaskCommentRequest("Root"));
        await AssertHint("created");
        var reply = await PostJsonAsync<TaskCommentResponse>(client, endpoint, new CreateTaskCommentRequest("Reply", root.Id));
        await AssertHint("created");
        foreach (var comment in new[] { root, reply })
        {
            var commentEndpoint = $"{endpoint}/{comment.Id}";
            (await client.PutAsJsonAsync(commentEndpoint, new UpdateTaskCommentRequest("Updated", comment.Version)))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            await AssertHint("updated");
            var latest = await GetJsonAsync<TaskCommentContentResponse>(client, commentEndpoint);
            latest.Content.Should().Be("Updated");
            (await client.PutAsJsonAsync(commentEndpoint, new UpdateTaskCommentRequest("Stale", comment.Version)))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        (await outsider.PostAsJsonAsync(endpoint, new CreateTaskCommentRequest("Denied")))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var comment in new[] { reply, root })
        {
            var latest = await GetJsonAsync<TaskCommentContentResponse>(client, $"{endpoint}/{comment.Id}");
            (await client.DeleteAsync($"{endpoint}/{comment.Id}?version={latest.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            await AssertHint("deleted");
        }
        (await GetJsonAsync<TaskCommentPageResponse>(client, endpoint)).Items.Should().BeEmpty();
        await second.Invoke("LeaveBoard", board.Id);
        await PostJsonAsync<TaskCommentResponse>(client, endpoint, new CreateTaskCommentRequest("After leaving"));
        await origin.WaitForCommentNotifications(count + 1);
        await second.Barrier();
        second.CommentNotifications.Should().HaveCount(count);
    }

    [Fact]
    public async Task TaskMutations_NotifyCommittedRestState_ToSameBoardSessionsOnly()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var outsiderClient = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var outsider = await RegisterAsync(outsiderClient);
        Authenticate(client, owner.Token);
        Authenticate(outsiderClient, outsider.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Tasks"));
        var board = await CreateBoard(client, project.Id, "Board");
        var otherBoard = await CreateBoard(client, project.Id, "Other board");
        var column = await PostJsonAsync<CreateColumnResponse>(client, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Backlog"));
        var status = await PostJsonAsync<CreateStatusResponse>(client, $"/api/boards/{board.Id}/statuses", new CreateStatusRequest("Open"));
        using var origin = await HubSocket.Connect(factory.Server, owner.Token, true);
        using var secondSession = await HubSocket.Connect(factory.Server, owner.Token, false);
        using var unrelated = await HubSocket.Connect(factory.Server, owner.Token, true);
        await origin.Invoke("JoinBoard", board.Id);
        await secondSession.Invoke("JoinBoard", board.Id);
        await unrelated.Invoke("JoinBoard", otherBoard.Id);
        var endpoint = $"/api/boards/{board.Id}/tasks";
        var count = 0;
        var dueDate = DateTime.UtcNow.Date.AddDays(1);
        var created = await PostJsonAsync<CreateTaskResponse>(client, endpoint,
            new CreateTaskRequest(column.Id, "Task", null, null, 1, status.Id, dueDate));
        var taskEndpoint = $"{endpoint}/{created.Id}";
        async Task<GetTaskDetailsResponse> ReadTask() => await GetJsonAsync<GetTaskDetailsResponse>(client, taskEndpoint);
        async Task AssertNotification(string reason, Guid? taskId = null)
        {
            count++;
            foreach (var socket in new[] { origin, secondSession })
            {
                await socket.WaitForTaskNotifications(count);
                await socket.Barrier();
                socket.TaskNotifications.Should().HaveCount(count);
                var payload = socket.TaskNotifications[^1];
                payload.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("projectId", "boardId", "taskId", "reason");
                payload.GetProperty("projectId").GetGuid().Should().Be(project.Id);
                payload.GetProperty("boardId").GetGuid().Should().Be(board.Id);
                payload.GetProperty("taskId").GetGuid().Should().Be(taskId ?? created.Id);
                payload.GetProperty("reason").GetString().Should().Be(reason);
            }
            await unrelated.Barrier();
            unrelated.TaskNotifications.Should().BeEmpty();
        }
        await AssertNotification("created");
        (await ReadTask()).Title.Should().Be("Task");
        (await client.PutAsJsonAsync(taskEndpoint, new UpdateTaskRequest("Updated", "Latest metadata", null, status.Id, dueDate, (await ReadTask()).Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertNotification("updated");
        (await ReadTask()).Description.Should().Be("Latest metadata");
        (await client.PatchAsJsonAsync($"{taskEndpoint}/position", new UpdateTaskPositionRequest(column.Id, 1, (await ReadTask()).Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertNotification("moved");
        foreach (var active in new[] { false, true, false })
        {
            (await client.PatchAsJsonAsync($"{taskEndpoint}/active-state", new UpdateTaskActiveStateRequest(active, (await ReadTask()).Version)))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            await AssertNotification(active ? "reactivated" : "deactivated");
            (await ReadTask()).IsActive.Should().Be(active);
        }
        // Meaningful edits retain significant history. Use a routine-only task to exercise deletion hints.
        (await client.DeleteAsync($"{taskEndpoint}?version={(await ReadTask()).Version}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var disposable = await PostJsonAsync<CreateTaskResponse>(client, endpoint,
            new CreateTaskRequest(column.Id, "Disposable", null, null, 2, status.Id, dueDate));
        await AssertNotification("created", disposable.Id);
        var disposableEndpoint = $"{endpoint}/{disposable.Id}";
        (await client.PatchAsJsonAsync($"{disposableEndpoint}/active-state", new UpdateTaskActiveStateRequest(false, disposable.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertNotification("deactivated", disposable.Id);
        var disposableState = await GetJsonAsync<GetTaskDetailsResponse>(client, disposableEndpoint);
        (await client.DeleteAsync($"{disposableEndpoint}?version={disposableState.Version}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertNotification("deleted", disposable.Id);
        (await client.GetAsync(disposableEndpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync(endpoint, new CreateTaskRequest(column.Id, "", null, null, 1, status.Id, dueDate))).IsSuccessStatusCode.Should().BeFalse();
        (await outsiderClient.PostAsJsonAsync(endpoint, new CreateTaskRequest(column.Id, "Unauthorized", null, null, 1, status.Id, dueDate)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var remaining = await PostJsonAsync<CreateTaskResponse>(client, endpoint,
            new CreateTaskRequest(column.Id, "Remaining", null, null, 1, status.Id, dueDate));
        count++;
        foreach (var socket in new[] { origin, secondSession }) await socket.WaitForTaskNotifications(count);
        (await client.PutAsJsonAsync($"{endpoint}/{remaining.Id}", new UpdateTaskRequest("Stale", null, null, status.Id, dueDate, 0)))
            .IsSuccessStatusCode.Should().BeFalse();
        foreach (var socket in new[] { origin, secondSession, unrelated }) await socket.Barrier();
        origin.TaskNotifications.Should().HaveCount(count);
        secondSession.TaskNotifications.Should().HaveCount(count);
        unrelated.TaskNotifications.Should().BeEmpty();
    }

    [Fact]
    public async Task ColumnRestResponse_CompletesBeforeBackgroundDelivery_WhichUsesItsOwnScope()
    {
        var gate = new ColumnDeliveryGate();
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => {
            var accessRegistration = services.Last(service => service.ServiceType == typeof(IBoardReadAccessService));
            services.AddScoped<IBoardReadAccessService>(provider => new GatedBoardAccess(
                (IBoardReadAccessService)ActivatorUtilities.CreateInstance(provider, accessRegistration.ImplementationType!), gate));
        }));
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Queue"));
        var board = await PostJsonAsync<CreateBoardResponse>(client, $"/api/projects/{project.Id}/boards",
            new CreateBoardRequest("Board", "Test", DateTime.UtcNow.Date, DateTime.UtcNow.Date.AddDays(2)));
        using var socket = await HubSocket.Connect(factory.Server, owner.Token, true);
        await socket.Invoke("JoinBoard", board.Id);
        gate.Enabled = true;
        var endpoint = $"/api/boards/{board.Id}/columns";
        try {
            using var response = await client.PostAsJsonAsync(endpoint, new CreateColumnRequest("Queued column"))
                .WaitAsync(TimeSpan.FromSeconds(5));
            response.IsSuccessStatusCode.Should().BeTrue();
            var column = await response.Content.ReadFromJsonAsync<CreateColumnResponse>();
            column.Should().NotBeNull();
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            gate.Continue.Task.IsCompleted.Should().BeFalse();
            gate.Continue.TrySetResult();
            await socket.WaitForColumnNotifications(1);
            socket.ColumnNotifications[0].GetProperty("reason").GetString().Should().Be("created");
            (await client.GetFromJsonAsync<List<GetColumnListItemResponse>>(endpoint))!
                .Should().Contain(c => c.Id == column!.Id && c.Name == "Queued column");
        } finally {
            gate.Continue.TrySetResult();
        }
    }

    private sealed class ColumnDeliveryGate
    {
        public volatile bool Enabled;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class GatedBoardAccess : IBoardReadAccessService
    {
        private readonly IBoardReadAccessService _inner;
        private readonly ColumnDeliveryGate _gate;

        public GatedBoardAccess(IBoardReadAccessService inner, ColumnDeliveryGate gate)
        {
            _inner = inner;
            _gate = gate;
        }

        public async Task EnsureCanReadBoardAsync(Guid boardId, string userId, string message, CancellationToken ct)
        {
            if (_gate.Enabled) {
                _gate.Started.TrySetResult();
                await _gate.Continue.Task.WaitAsync(ct);
            }
            await _inner.EnsureCanReadBoardAsync(boardId, userId, message, ct);
        }
    }

    [Fact]
    public async Task ColumnMutations_NotifySameUserSessionsAfterCommit_AndIsolateOtherBoards()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var outsiderClient = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var outsider = await RegisterAsync(outsiderClient);
        Authenticate(client, owner.Token);
        Authenticate(outsiderClient, outsider.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Columns"));
        var board = await CreateBoard(client, project.Id, "Board");
        var otherBoard = await CreateBoard(client, project.Id, "Other board");
        using var origin = await HubSocket.Connect(factory.Server, owner.Token, true);
        using var secondSession = await HubSocket.Connect(factory.Server, owner.Token, false);
        using var unrelated = await HubSocket.Connect(factory.Server, owner.Token, true);
        await origin.Invoke("JoinBoard", board.Id);
        await secondSession.Invoke("JoinBoard", board.Id);
        await unrelated.Invoke("JoinBoard", otherBoard.Id);
        var endpoint = $"/api/boards/{board.Id}/columns";
        var count = 0;

        async Task AssertNotification(string reason)
        {
            count++;
            foreach (var socket in new[] { origin, secondSession })
            {
                await socket.WaitForColumnNotifications(count);
                await socket.Barrier();
                socket.ColumnNotifications.Should().HaveCount(count);
                var payload = socket.ColumnNotifications[^1];
                payload.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("projectId", "boardId", "reason");
                payload.GetProperty("projectId").GetGuid().Should().Be(project.Id);
                payload.GetProperty("boardId").GetGuid().Should().Be(board.Id);
                payload.GetProperty("reason").GetString().Should().Be(reason);
            }
            await unrelated.Barrier();
            unrelated.ColumnNotifications.Should().BeEmpty();
        }
        async Task<GetColumnListItemResponse> ReadColumn(Guid id) =>
            (await client.GetFromJsonAsync<List<GetColumnListItemResponse>>(endpoint))!.Single(c => c.Id == id);

        var first = await PostJsonAsync<CreateColumnResponse>(client, endpoint, new CreateColumnRequest("Backlog"));
        (await ReadColumn(first.Id)).Name.Should().Be("Backlog");
        await AssertNotification("created");
        var second = await PostJsonAsync<CreateColumnResponse>(client, endpoint, new CreateColumnRequest("Ready"));
        await AssertNotification("created");
        var columnEndpoint = $"{endpoint}/{first.Id}";
        (await client.PutAsJsonAsync(columnEndpoint, new UpdateColumnRequest("Todo", (await ReadColumn(first.Id)).Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReadColumn(first.Id)).Name.Should().Be("Todo");
        await AssertNotification("updated");
        (await client.PatchAsJsonAsync($"{columnEndpoint}/order", new ReorderColumnRequest(2, (await ReadColumn(first.Id)).Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReadColumn(first.Id)).Order.Should().Be(2);
        await AssertNotification("reordered");
        foreach (var active in new[] { false, true, false })
        {
            (await client.PatchAsJsonAsync($"{columnEndpoint}/active-state", new UpdateColumnActiveStateRequest(active, (await ReadColumn(first.Id)).Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await ReadColumn(first.Id)).IsActive.Should().Be(active);
            await AssertNotification(active ? "restored" : "deleted");
        }
        (await client.DeleteAsync($"{columnEndpoint}?version={(await ReadColumn(first.Id)).Version}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertNotification("deleted");
        (await client.GetFromJsonAsync<List<GetColumnListItemResponse>>(endpoint))!.Should().NotContain(c => c.Id == first.Id);

        (await client.PostAsJsonAsync(endpoint, new CreateColumnRequest(""))).IsSuccessStatusCode.Should().BeFalse();
        (await outsiderClient.PostAsJsonAsync(endpoint, new CreateColumnRequest("Unauthorized"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Stale xmin must fail persistence without publishing.
        (await client.PutAsJsonAsync($"{endpoint}/{second.Id}", new UpdateColumnRequest("Stale", 0))).IsSuccessStatusCode.Should().BeFalse();
        foreach (var socket in new[] { origin, secondSession, unrelated }) await socket.Barrier();
        origin.ColumnNotifications.Should().HaveCount(count);
        secondSession.ColumnNotifications.Should().HaveCount(count);
        unrelated.ColumnNotifications.Should().BeEmpty();
    }

    [Fact]
    public async Task StatusMutations_NotifySameUserSessionsAfterCommit_AndIsolateOtherBoards()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var outsiderClient = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var outsider = await RegisterAsync(outsiderClient);
        Authenticate(client, owner.Token);
        Authenticate(outsiderClient, outsider.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Statuses"));
        var board = await CreateBoard(client, project.Id, "Board");
        var otherBoard = await CreateBoard(client, project.Id, "Other board");
        using var origin = await HubSocket.Connect(factory.Server, owner.Token, true);
        using var secondSession = await HubSocket.Connect(factory.Server, owner.Token, false);
        using var unrelated = await HubSocket.Connect(factory.Server, owner.Token, true);
        await origin.Invoke("JoinBoard", board.Id);
        await secondSession.Invoke("JoinBoard", board.Id);
        await unrelated.Invoke("JoinBoard", otherBoard.Id);
        var endpoint = $"/api/boards/{board.Id}/statuses";
        var count = 0;

        async Task AssertNotification(string reason)
        {
            count++;
            foreach (var socket in new[] { origin, secondSession })
            {
                await socket.WaitForStatusNotifications(count);
                await socket.Barrier();
                socket.StatusNotifications.Should().HaveCount(count);
                var payload = socket.StatusNotifications[^1];
                payload.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("projectId", "boardId", "reason");
                payload.GetProperty("projectId").GetGuid().Should().Be(project.Id);
                payload.GetProperty("boardId").GetGuid().Should().Be(board.Id);
                payload.GetProperty("reason").GetString().Should().Be(reason);
            }
            await unrelated.Barrier();
            unrelated.StatusNotifications.Should().BeEmpty();
        }
        async Task<GetStatusListItemResponse> ReadStatus(Guid id) =>
            (await GetJsonAsync<List<GetStatusListItemResponse>>(client, endpoint)).Single(c => c.Id == id);

        var first = await PostJsonAsync<CreateStatusResponse>(client, endpoint, new CreateStatusRequest("Backlog"));
        (await ReadStatus(first.Id)).Name.Should().Be("Backlog");
        await AssertNotification("created");
        var second = await PostJsonAsync<CreateStatusResponse>(client, endpoint, new CreateStatusRequest("Ready"));
        await AssertNotification("created");
        var statusEndpoint = $"{endpoint}/{first.Id}";
        (await client.PutAsJsonAsync(statusEndpoint, new UpdateStatusRequest("Todo", (await ReadStatus(first.Id)).Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReadStatus(first.Id)).Name.Should().Be("Todo");
        await AssertNotification("updated");
        (await client.PatchAsJsonAsync($"{statusEndpoint}/order", new ReorderStatusRequest(2, (await ReadStatus(first.Id)).Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetJsonAsync<List<GetStatusListItemResponse>>(client, endpoint)).Select(status => status.Id)
            .Should().Equal(second.Id, first.Id);
        await AssertNotification("reordered");
        foreach (var active in new[] { false, true, false })
        {
            (await client.PatchAsJsonAsync($"{statusEndpoint}/active-state", new UpdateStatusActiveStateRequest(active, (await ReadStatus(first.Id)).Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await ReadStatus(first.Id)).IsActive.Should().Be(active);
            await AssertNotification(active ? "reactivated" : "deactivated");
        }
        (await client.DeleteAsync($"{statusEndpoint}?version={(await ReadStatus(first.Id)).Version}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertNotification("deleted");
        (await GetJsonAsync<List<GetStatusListItemResponse>>(client, endpoint)).Should().NotContain(c => c.Id == first.Id);

        (await client.PostAsJsonAsync(endpoint, new CreateStatusRequest(""))).IsSuccessStatusCode.Should().BeFalse();
        (await outsiderClient.PostAsJsonAsync(endpoint, new CreateStatusRequest("Unauthorized"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Stale xmin must fail persistence without publishing.
        (await client.PutAsJsonAsync($"{endpoint}/{second.Id}", new UpdateStatusRequest("Stale", 0))).IsSuccessStatusCode.Should().BeFalse();
        (await client.PatchAsJsonAsync($"{endpoint}/{second.Id}/order", new ReorderStatusRequest(1, 0))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        foreach (var socket in new[] { origin, secondSession, unrelated }) await socket.Barrier();
        origin.StatusNotifications.Should().HaveCount(count);
        secondSession.StatusNotifications.Should().HaveCount(count);
        unrelated.StatusNotifications.Should().BeEmpty();
    }


    [Fact]
    public async Task WebSocketOverKestrel_AuthenticatesBrowserQueryToken_AndAllowsAuthorizedBoardSubscription()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        factory.UseKestrel(0);
        using var client = factory.CreateClient();
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Test"));
        var board = await CreateBoard(client, project.Id, "Board");
        var endpoint = new UriBuilder(client.BaseAddress!)
        {
            Scheme = "ws",
            Path = KanbanHub.Endpoint
        };

        using var unauthenticated = new ClientWebSocket();
        unauthenticated.Options.CollectHttpResponseDetails = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Func<Task> connectWithoutToken = () => unauthenticated.ConnectAsync(endpoint.Uri, timeout.Token);
        await connectWithoutToken.Should().ThrowAsync<WebSocketException>();
        unauthenticated.HttpStatusCode.Should().Be(HttpStatusCode.Unauthorized);

        endpoint.Query = $"access_token={Uri.EscapeDataString(owner.Token)}";
        using var socket = await HubSocket.Connect(endpoint.Uri);
        var joined = await socket.Invoke("JoinBoard", board.Id);
        joined.TryGetProperty("error", out _).Should().BeFalse();
        await socket.Close();
    }

    [Fact]
    public async Task Negotiate_RequiresTheExistingBearerAuthentication_AndQueryTokensDoNotAuthenticateRest()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var unauthenticated = await client.PostAsync($"{KanbanHub.Endpoint}/negotiate?negotiateVersion=1", null);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var user = await RegisterAsync(client);
        using var queryOnly = await client.PostAsync($"{KanbanHub.Endpoint}/negotiate?access_token={user.Token}", null);
        queryOnly.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var restQuery = await client.GetAsync($"/api/projects?access_token={user.Token}");
        restQuery.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Authenticate(client, user.Token);
        using var authenticated = await client.PostAsync($"{KanbanHub.Endpoint}/negotiate?negotiateVersion=1", null);
        authenticated.StatusCode.Should().Be(HttpStatusCode.OK);
        using var payload = JsonDocument.Parse(await authenticated.Content.ReadAsStringAsync());
        payload.RootElement.GetProperty("connectionToken").GetString().Should().NotBeNullOrEmpty();
        Authenticate(client, "invalid-token");
        using var invalid = await client.PostAsync($"{KanbanHub.Endpoint}/negotiate", null);
        invalid.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var socketClient = factory.Server.CreateWebSocketClient();
        Func<Task> connectWithoutToken = async () =>
        {
            using var socket = await socketClient.ConnectAsync(new Uri($"wss://localhost{KanbanHub.Endpoint}"), CancellationToken.None);
        };
        await connectWithoutToken.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task BoardSubscriptions_EnforceAccess_IsolateNotifications_IncludeSender_AndLeaveCleanly()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var outsider = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Test"));
        var boardA = await CreateBoard(client, project.Id, "Board A");
        var boardB = await CreateBoard(client, project.Id, "Board B");
        using var socketA = await HubSocket.Connect(factory.Server, owner.Token, queryToken: true);
        using var socketB = await HubSocket.Connect(factory.Server, owner.Token, queryToken: false);
        using var denied = await HubSocket.Connect(factory.Server, outsider.Token, queryToken: true);

        (await socketA.Invoke("JoinBoard", boardA.Id)).TryGetProperty("error", out _).Should().BeFalse();
        await socketA.Invoke("JoinBoard", boardA.Id); // Idempotent group join.
        await socketB.Invoke("JoinBoard", boardB.Id);
        var rejected = await denied.Invoke("JoinBoard", boardA.Id);
        rejected.GetProperty("error").GetString().Should().Contain("Board subscription unavailable.");
        var missing = await denied.Invoke("JoinBoard", Guid.NewGuid());
        missing.GetProperty("error").GetString().Should().Be(rejected.GetProperty("error").GetString());
        var invalid = await denied.Invoke("JoinBoard", Guid.Empty);
        invalid.GetProperty("error").GetString().Should().Be(rejected.GetProperty("error").GetString());
        factory.Services.GetRequiredService<BoardSubscriptions>().ForBoard(boardA.Id).Should().ContainSingle();
        Authenticate(client, outsider.Token);
        var unrelatedProject = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Unrelated", "Test"));
        var unrelatedBoard = await CreateBoard(client, unrelatedProject.Id, "Unrelated board");
        var crossProject = await socketA.Invoke("JoinBoard", unrelatedBoard.Id);
        crossProject.GetProperty("error").GetString().Should().Contain("Board subscription unavailable.");
        factory.Services.GetRequiredService<BoardSubscriptions>().ForBoard(unrelatedBoard.Id).Should().BeEmpty();
        using var deniedRest = await client.GetAsync($"/api/projects/{project.Id}/boards/{boardA.Id}");
        deniedRest.StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, owner.Token);

        var notification = new BoardResourceChanged(Guid.NewGuid(), boardA.Id, "task", Guid.NewGuid(), "updated", DateTimeOffset.UtcNow);
        await Publish(factory, notification);
        await socketA.Barrier();
        await socketB.Barrier();
        await denied.Barrier();
        socketA.Notifications.Should().ContainSingle();
        socketA.Notifications[0].GetProperty("eventId").GetGuid().Should().Be(notification.EventId);
        socketA.Notifications[0].EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "eventId", "boardId", "resourceType", "resourceId", "changeType", "occurredAt");
        socketB.Notifications.Should().BeEmpty();
        denied.Notifications.Should().BeEmpty();

        await socketA.Invoke("LeaveBoard", boardA.Id);
        await socketA.Invoke("LeaveBoard", boardA.Id);
        await Publish(factory, notification with { EventId = Guid.NewGuid() });
        await socketA.Barrier();
        socketA.Notifications.Should().ContainSingle();
        await socketA.Invoke("JoinBoard", boardB.Id);
        await Publish(factory, notification with { EventId = Guid.NewGuid(), BoardId = boardB.Id });
        await socketA.Barrier();
        await socketB.Barrier();
        socketA.Notifications.Should().HaveCount(2);
        socketB.Notifications.Should().ContainSingle();

        // REST remains independently available while connections are open.
        using var rest = await client.GetAsync($"/api/projects/{project.Id}/boards/{boardA.Id}");
        rest.StatusCode.Should().Be(HttpStatusCode.OK);
        await socketA.Close();
        var registry = factory.Services.GetRequiredService<BoardSubscriptions>();
        using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (registry.ForBoard(boardB.Id).Length != 1)
            await Task.Delay(20, cleanupTimeout.Token);
        registry.ForBoard(boardB.Id).Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevokedMembership_RemovesSubscription_OnPublicationOrRepeatedJoin(bool rejoinBeforePublication)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Test"));
        var board = await CreateBoard(client, project.Id, "Board");
        using var add = await client.PostAsJsonAsync($"/api/projects/{project.Id}/members", new AddProjectMemberRequest(member.UserId));
        add.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var socket = await HubSocket.Connect(factory.Server, member.Token, queryToken: true);
        var joined = await socket.Invoke("JoinBoard", board.Id);
        joined.TryGetProperty("error", out _).Should().BeFalse();
        using var remove = await client.DeleteAsync($"/api/projects/{project.Id}/members/{member.UserId}");
        remove.StatusCode.Should().Be(HttpStatusCode.NoContent);
        Authenticate(client, member.Token);
        using var deniedRest = await client.GetAsync($"/api/projects/{project.Id}/boards/{board.Id}");
        deniedRest.StatusCode.Should().Be(HttpStatusCode.NotFound);
        if (rejoinBeforePublication)
        {
            var rejected = await socket.Invoke("JoinBoard", board.Id);
            rejected.GetProperty("error").GetString().Should().Contain("Board subscription unavailable.");
            factory.Services.GetRequiredService<BoardSubscriptions>().ForBoard(board.Id).Should().BeEmpty();
        }
        await Publish(factory, new(Guid.NewGuid(), board.Id, "task", Guid.NewGuid(), "updated", DateTimeOffset.UtcNow));
        await socket.Barrier();
        socket.Notifications.Should().BeEmpty();
        factory.Services.GetRequiredService<BoardSubscriptions>().ForBoard(board.Id).Should().BeEmpty();
        var denied = await socket.Invoke("JoinBoard", board.Id);
        if (rejoinBeforePublication) socket.RevokedBoards.Should().BeEmpty();
        else socket.RevokedBoards.Should().Equal(board.Id);
        denied.GetProperty("error").GetString().Should().Contain("Board subscription unavailable.");
    }

    [Fact]
    public async Task Publisher_RechecksCredentialsBeforeSendingToAnExistingSubscription()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Test"));
        var board = await CreateBoard(client, project.Id, "Board");
        using var socket = await HubSocket.Connect(factory.Server, owner.Token, queryToken: true);
        await socket.Invoke("JoinBoard", board.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(owner.UserId);
            (await users.UpdateSecurityStampAsync(user!)).Succeeded.Should().BeTrue();
        }
        await Publish(factory, new(Guid.NewGuid(), board.Id, "board", board.Id, "updated", DateTimeOffset.UtcNow));
        factory.Services.GetRequiredService<BoardSubscriptions>().ForBoard(board.Id).Should().BeEmpty();
        // An existing connection also cannot invoke another hub operation with stale credentials.
        Func<Task> invoke = async () => await socket.Invoke("JoinBoard", board.Id);
        await invoke.Should().ThrowAsync<Exception>();
        socket.Notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task DelayedRevocation_DoesNotRemoveOrNotifyARenewedSubscription()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Realtime", "Test"));
        var board = await CreateBoard(client, project.Id, "Board");
        using var add = await client.PostAsJsonAsync($"/api/projects/{project.Id}/members", new AddProjectMemberRequest(member.UserId));
        add.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var socket = await HubSocket.Connect(factory.Server, member.Token, queryToken: true);
        (await socket.Invoke("JoinBoard", board.Id)).TryGetProperty("error", out _).Should().BeFalse();
        var subscriptions = factory.Services.GetRequiredService<BoardSubscriptions>();
        var original = subscriptions.ForBoard(board.Id).Single();
        using var remove = await client.DeleteAsync($"/api/projects/{project.Id}/members/{member.UserId}");
        remove.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var delayedAccess = new DelayedDeniedBoardAccess(services.GetRequiredService<IBoardReadAccessService>());
        using var notifier = new SignalRBoardChangeNotifier(services.GetRequiredService<IHubContext<KanbanHub>>(),
            subscriptions, delayedAccess, services.GetRequiredService<KanbanCore.Api.Auth.ActiveUserTokenValidator>(),
            services.GetRequiredService<ILogger<SignalRBoardChangeNotifier>>());
        var notification = new BoardResourceChanged(Guid.NewGuid(), board.Id, "board", board.Id, "updated", DateTimeOffset.UtcNow);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var publishing = notifier.NotifyAsync(notification, timeout.Token);
        await delayedAccess.DeniedCheck.Task.WaitAsync(timeout.Token);
        try
        {
            using var restore = await client.PatchAsync($"/api/projects/{project.Id}/members/{member.UserId}/reactivate", null);
            restore.StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await socket.Invoke("JoinBoard", board.Id)).TryGetProperty("error", out _).Should().BeFalse();
            subscriptions.ForBoard(board.Id).Single().Generation.Should().NotBe(original.Generation);
        }
        finally { delayedAccess.Continue.TrySetResult(); }
        await publishing;
        await socket.Barrier();
        socket.RevokedBoards.Should().BeEmpty();
        subscriptions.ForBoard(board.Id).Should().ContainSingle();
        await Publish(factory, notification with { EventId = Guid.NewGuid() });
        await socket.Barrier();
        socket.Notifications.Should().ContainSingle();
    }

    private sealed class DelayedDeniedBoardAccess : IBoardReadAccessService
    {
        private readonly IBoardReadAccessService _inner;

        public DelayedDeniedBoardAccess(IBoardReadAccessService inner)
        {
            _inner = inner;
        }

        public TaskCompletionSource DeniedCheck { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task EnsureCanReadBoardAsync(Guid boardId, string userId, string message, CancellationToken ct)
        {
            try { await _inner.EnsureCanReadBoardAsync(boardId, userId, message, ct); }
            catch (ExpectedApplicationException)
            {
                DeniedCheck.TrySetResult();
                await Continue.Task.WaitAsync(ct);
                throw;
            }
        }
    }

    private static Task<CreateBoardResponse> CreateBoard(HttpClient client, Guid projectId, string name) =>
        PostJsonAsync<CreateBoardResponse>(client, $"/api/projects/{projectId}/boards",
            new CreateBoardRequest(name, "Test", DateTime.UtcNow.Date, DateTime.UtcNow.Date.AddDays(2)));

    private static async Task Publish(KanbanApiFactory factory, BoardResourceChanged notification)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IBoardChangeNotifier>().NotifyAsync(notification);
    }

    // Exercise the actual JSON hub protocol without a second client dependency.
    private sealed class HubSocket : IDisposable
    {
        private readonly Queue<string> _messages = new();
        private string _buffer = "";
        private int _invocation;

        private readonly WebSocket _socket;

        public HubSocket(WebSocket socket)
        {
            _socket = socket;
        }

        public List<JsonElement> Notifications { get; } = new();
        public List<JsonElement> ColumnNotifications { get; } = new();
        public List<JsonElement> CommentNotifications { get; } = new();
        public List<JsonElement> TaskNotifications { get; } = new();
        public List<JsonElement> StatusNotifications { get; } = new();
        public List<Guid> RevokedBoards { get; } = new();

        public static async Task<HubSocket> Connect(Uri endpoint)
        {
            var socket = new ClientWebSocket();
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await socket.ConnectAsync(endpoint, timeout.Token);
                return await Handshake(socket);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        public static async Task<HubSocket> Connect(TestServer server, string token, bool queryToken)
        {
            var client = server.CreateWebSocketClient();
            if (!queryToken) client.ConfigureRequest = request => request.Headers.Authorization = $"Bearer {token}";
            var uri = $"wss://localhost{KanbanHub.Endpoint}";
            if (queryToken) uri += $"?access_token={token}";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var socket = await client.ConnectAsync(new Uri(uri), timeout.Token);
            return await Handshake(socket);
        }

        private static async Task<HubSocket> Handshake(WebSocket socket)
        {
            var hub = new HubSocket(socket);
            await hub.Send(new { protocol = "json", version = 1 });
            (await hub.Read()).TryGetProperty("error", out _).Should().BeFalse();
            return hub;
        }

        public async Task<JsonElement> Invoke(string method, Guid boardId)
        {
            var id = (++_invocation).ToString();
            await Send(new { type = 1, invocationId = id, target = method, arguments = new[] { boardId } });
            while (true)
            {
                var message = await Read();
                var type = message.GetProperty("type").GetInt32();
                if (type == 1)
                {
                    if (message.GetProperty("target").GetString() == KanbanHub.SubscriptionRevokedEvent)
                        RevokedBoards.Add(message.GetProperty("arguments")[0].GetGuid());
                    else if (message.GetProperty("target").GetString() == KanbanHub.ColumnsChangedEvent)
                        ColumnNotifications.Add(message.GetProperty("arguments")[0].Clone());
                    else if (message.GetProperty("target").GetString() == KanbanHub.CommentsChangedEvent)
                        CommentNotifications.Add(message.GetProperty("arguments")[0].Clone());
                    else if (message.GetProperty("target").GetString() == KanbanHub.TasksChangedEvent)
                        TaskNotifications.Add(message.GetProperty("arguments")[0].Clone());
                    else if (message.GetProperty("target").GetString() == KanbanHub.StatusesChangedEvent)
                        StatusNotifications.Add(message.GetProperty("arguments")[0].Clone());
                    else
                    {
                        message.GetProperty("target").GetString().Should().Be(KanbanHub.ChangedEvent);
                        Notifications.Add(message.GetProperty("arguments")[0].Clone());
                    }
                }
                else if (type == 3 && message.GetProperty("invocationId").GetString() == id)
                    return message;
                else if (type == 7)
                    throw new InvalidOperationException("Hub connection closed.");
            }
        }

        public async Task Barrier() => await Invoke("LeaveBoard", Guid.Empty);

        public async Task WaitForColumnNotifications(int count)
        {
            while (ColumnNotifications.Count < count)
            {
                var message = await Read();
                message.GetProperty("type").GetInt32().Should().Be(1);
                message.GetProperty("target").GetString().Should().Be(KanbanHub.ColumnsChangedEvent);
                ColumnNotifications.Add(message.GetProperty("arguments")[0].Clone());
            }
        }

        private async Task Send(object message)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message) + '\u001e');
            await _socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        }

        private async Task<JsonElement> Read()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (_messages.Count == 0)
            {
                var bytes = new byte[8192];
                var result = await _socket.ReceiveAsync(bytes.AsMemory(), timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                    throw new InvalidOperationException("Hub connection closed.");
                _buffer += Encoding.UTF8.GetString(bytes, 0, result.Count);
                int separator;
                while ((separator = _buffer.IndexOf('\u001e')) >= 0)
                {
                    _messages.Enqueue(_buffer[..separator]);
                    _buffer = _buffer[(separator + 1)..];
                }
            }
            using var document = JsonDocument.Parse(_messages.Dequeue());
            return document.RootElement.Clone();
        }

        public async Task WaitForCommentNotifications(int count)
        {
            while (CommentNotifications.Count < count)
            {
                var message = await Read();
                message.GetProperty("type").GetInt32().Should().Be(1);
                message.GetProperty("target").GetString().Should().Be(KanbanHub.CommentsChangedEvent);
                CommentNotifications.Add(message.GetProperty("arguments")[0].Clone());
            }
        }

        public async Task WaitForTaskNotifications(int count)
        {
            while (TaskNotifications.Count < count)
            {
                var message = await Read();
                message.GetProperty("type").GetInt32().Should().Be(1);
                message.GetProperty("target").GetString().Should().Be(KanbanHub.TasksChangedEvent);
                TaskNotifications.Add(message.GetProperty("arguments")[0].Clone());
            }
        }

        public async Task WaitForStatusNotifications(int count)
        {
            while (StatusNotifications.Count < count)
            {
                var message = await Read();
                message.GetProperty("type").GetInt32().Should().Be(1);
                message.GetProperty("target").GetString().Should().Be(KanbanHub.StatusesChangedEvent);
                StatusNotifications.Add(message.GetProperty("arguments")[0].Clone());
            }
        }

        public async Task Close()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
        }

        public void Dispose() => _socket.Dispose();
    }
}
