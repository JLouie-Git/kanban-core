using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.GetList;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class TaskCompletionEndpointsTests(PostgresContainerFixture postgres) : ApiEndpointTestBase(postgres)
{
    [Fact]
    public async Task TaskCompletion_ShouldFollowAssignedStatusAndReevaluateBoard()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var ownerClient = CreateClient(factory);
        var owner = await RegisterAsync(ownerClient);
        Authenticate(ownerClient, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(ownerClient, "/api/projects", new CreateProjectRequest("Project", "Completion"));
        var board = await PostJsonAsync<CreateBoardResponse>(ownerClient, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, DateTime.UtcNow.Date.AddDays(-2), DateTime.UtcNow.Date.AddDays(-1)));
        var column = await PostJsonAsync<CreateColumnResponse>(ownerClient, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Tasks"));
        var statusesUrl = $"/api/boards/{board.Id}/statuses";
        var tasksUrl = $"/api/boards/{board.Id}/tasks";
        var open = await PostJsonAsync<CreateStatusResponse>(ownerClient, statusesUrl, new CreateStatusRequest("Open"));
        var active = await PostJsonAsync<CreateStatusResponse>(ownerClient, statusesUrl, new CreateStatusRequest("In progress"));
        var done = await PostJsonAsync<CreateStatusResponse>(ownerClient, statusesUrl, new CreateStatusRequest("Done", true));
        var verified = await PostJsonAsync<CreateStatusResponse>(ownerClient, statusesUrl, new CreateStatusRequest("Verified", true));
        (await Summary()).Status.Should().Be(BoardStatus.Overdue);
        done.IsCompleted.Should().BeTrue();
        open.IsCompleted.Should().BeFalse();
        var createdDone = await PostJsonAsync<CreateTaskResponse>(ownerClient, tasksUrl,
            new CreateTaskRequest(column.Id, "Created done", null, null, 1, done.Id, DateTime.UtcNow.Date.AddDays(1)));
        createdDone.IsCompleted.Should().BeTrue();
        createdDone.CompletedAt.Should().NotBeNull();
        createdDone.CompletedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        var initialBoardCompletion = (await Summary()).CompletedAt;
        initialBoardCompletion.Should().NotBeNull();
        var additionalDone = await PostJsonAsync<CreateTaskResponse>(ownerClient, tasksUrl,
            new CreateTaskRequest(column.Id, "Additional done", null, null, 2, done.Id, DateTime.UtcNow.Date.AddDays(1)));
        (await Summary()).CompletedAt.Should().Be(initialBoardCompletion);
        (await ownerClient.PatchAsJsonAsync($"{tasksUrl}/{additionalDone.Id}/active-state", new UpdateTaskActiveStateRequest(false, additionalDone.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Summary()).CompletedAt.Should().Be(initialBoardCompletion);
        var createdOpen = await PostJsonAsync<CreateTaskResponse>(ownerClient, tasksUrl,
            new CreateTaskRequest(column.Id, "Created open", null, null, 2, open.Id, DateTime.UtcNow.Date.AddDays(1)));
        createdOpen.CompletedAt.Should().BeNull();
        (await Summary()).Status.Should().Be(BoardStatus.Overdue);

        var task = await Details(createdOpen.Id);
        task = await ChangeStatus(task, active.Id);
        task.CompletedAt.Should().BeNull();
        task = await ChangeStatus(task, done.Id);
        var completedAt = task.CompletedAt;
        completedAt.Should().NotBeNull();
        (await Summary()).Status.Should().Be(BoardStatus.Completed);
        var boardCompletion = (await Summary()).CompletedAt;
        boardCompletion.Should().BeAfter(initialBoardCompletion!.Value);
        task = await ChangeStatus(task, verified.Id);
        (await Summary()).CompletedAt.Should().Be(boardCompletion);
        task.CompletedAt.Should().Be(completedAt);
        (await ownerClient.PutAsJsonAsync($"{statusesUrl}/{verified.Id}", new UpdateStatusRequest("Reviewed", verified.Version, true)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Details(task.Id)).CompletedAt.Should().Be(completedAt);

        var statuses = await GetJsonAsync<List<GetStatusListItemResponse>>(ownerClient, statusesUrl);
        var current = statuses.Single(status => status.Id == verified.Id);
        current.IsCompleted.Should().BeTrue();
        (await ownerClient.PutAsJsonAsync($"{statusesUrl}/{verified.Id}", new UpdateStatusRequest(current.Name, current.Version, false)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var reopened = await Details(task.Id);
        reopened.IsCompleted.Should().BeFalse();
        reopened.CompletedAt.Should().BeNull();
        (await Summary()).Status.Should().Be(BoardStatus.Overdue);
        // The bulk completion change invalidates any task draft based on the previous version.
        (await ownerClient.PutAsJsonAsync($"{tasksUrl}/{task.Id}", new UpdateTaskRequest(task.Title, null, null, open.Id, task.DueDate, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        statuses = await GetJsonAsync<List<GetStatusListItemResponse>>(ownerClient, statusesUrl);
        current = statuses.Single(status => status.Id == verified.Id);
        (await ownerClient.PutAsJsonAsync($"{statusesUrl}/{verified.Id}", new UpdateStatusRequest(current.Name, current.Version, true)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        task = await Details(task.Id);
        task.CompletedAt.Should().BeOnOrAfter(completedAt!.Value);
        (await Summary()).Status.Should().Be(BoardStatus.Completed);
        var list = await GetJsonAsync<List<GetTaskListItemResponse>>(ownerClient, $"{tasksUrl}?columnId={column.Id}");
        list.Single(item => item.Id == task.Id).CompletedAt.Should().Be(task.CompletedAt);
        list.Single(item => item.Id == task.Id).IsCompleted.Should().BeTrue();

        task = await ChangeStatus(task, open.Id);
        task.CompletedAt.Should().BeNull();
        task.DueDate.Should().Be(createdOpen.DueDate);
        (await Summary()).Status.Should().Be(BoardStatus.Overdue);
        (await ownerClient.PatchAsJsonAsync($"{tasksUrl}/{task.Id}/active-state", new UpdateTaskActiveStateRequest(false, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Summary()).Status.Should().Be(BoardStatus.Completed);

        var completedTask = await Details(createdDone.Id);
        var taskCompletionBeforeDeactivation = completedTask.CompletedAt;
        (await ownerClient.PatchAsJsonAsync($"{tasksUrl}/{completedTask.Id}/active-state", new UpdateTaskActiveStateRequest(false, completedTask.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Summary()).Status.Should().Be(BoardStatus.Overdue);
        completedTask = await Details(completedTask.Id);
        completedTask.CompletedAt.Should().Be(taskCompletionBeforeDeactivation);
        (await ownerClient.PatchAsJsonAsync($"{tasksUrl}/{completedTask.Id}/active-state", new UpdateTaskActiveStateRequest(true, completedTask.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var reactivatedCompletion = (await Summary()).CompletedAt;
        (await Details(completedTask.Id)).CompletedAt.Should().Be(taskCompletionBeforeDeactivation);
        reactivatedCompletion.Should().NotBeNull();
        task = await Details(task.Id);
        (await ownerClient.PatchAsJsonAsync($"{tasksUrl}/{task.Id}/active-state", new UpdateTaskActiveStateRequest(true, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Summary()).Status.Should().Be(BoardStatus.Overdue);
        task = await Details(task.Id);
        (await ownerClient.PatchAsJsonAsync($"{tasksUrl}/{task.Id}/active-state", new UpdateTaskActiveStateRequest(false, task.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Summary()).CompletedAt.Should().BeAfter(reactivatedCompletion!.Value);

        Task<GetTaskDetailsResponse> Details(Guid id) => GetJsonAsync<GetTaskDetailsResponse>(ownerClient, $"{tasksUrl}/{id}");
        async Task<GetBoardWorkspaceSummaryResponse> Summary()
        {
            var summary = await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(ownerClient, $"/api/projects/{project.Id}/boards/{board.Id}/workspace-summary");
            var details = await GetJsonAsync<GetBoardDetailsResponse>(ownerClient, $"/api/projects/{project.Id}/boards/{board.Id}");
            details.Status.Should().Be(summary.Status);
            details.EndDate.Should().Be(board.EndDate);
            details.CompletedAt.Should().Be(summary.CompletedAt);
            summary.CompletedAt.HasValue.Should().Be(summary.Status == BoardStatus.Completed);
            if (summary.CompletedAt.HasValue)
                summary.CompletedAt.Value.Kind.Should().Be(DateTimeKind.Utc);
            var drawer = await GetJsonAsync<GetBoardDrawerDetailsResponse>(ownerClient, $"/api/projects/{project.Id}/boards/{board.Id}/drawer");
            drawer.CompletedAt.Should().Be(summary.CompletedAt);
            drawer.Status.Should().Be(summary.Status);
            var boards = await GetJsonAsync<PagedResponse<GetProjectBoardListItemResponse>>(ownerClient, $"/api/projects/{project.Id}/boards/project-list");
            boards.Items.Single(item => item.Id == board.Id).CompletedAt.Should().Be(summary.CompletedAt);
            return summary;
        }
        async Task<GetTaskDetailsResponse> ChangeStatus(GetTaskDetailsResponse item, Guid statusId)
        {
            (await ownerClient.PutAsJsonAsync($"{tasksUrl}/{item.Id}", new UpdateTaskRequest(item.Title, item.Description, item.AssigneeUserId, statusId, item.DueDate, item.Version)))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            return await Details(item.Id);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatusRename_ShouldPreserveCompletion_WhenSettingIsOmittedOrNull(bool includeNull)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Project", "Completion compatibility"));
        var board = await PostJsonAsync<CreateBoardResponse>(client, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, null, null));
        var column = await PostJsonAsync<CreateColumnResponse>(client, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Tasks"));
        var statusesUrl = $"/api/boards/{board.Id}/statuses";
        var status = await PostJsonAsync<CreateStatusResponse>(client, statusesUrl, new CreateStatusRequest("Done", true));
        var task = await PostJsonAsync<CreateTaskResponse>(client, $"/api/boards/{board.Id}/tasks",
            new CreateTaskRequest(column.Id, "Task", null, null, 1, status.Id, DateTime.UtcNow.Date.AddDays(1)));
        var rename = new Dictionary<string, object?> { ["name"] = "Reviewed", ["version"] = status.Version };
        var before = await GetJsonAsync<GetTaskDetailsResponse>(client, $"/api/boards/{board.Id}/tasks/{task.Id}");
        if (includeNull)
            rename["isCompleted"] = null;

        (await client.PutAsJsonAsync($"{statusesUrl}/{status.Id}", rename)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var statuses = await GetJsonAsync<List<GetStatusListItemResponse>>(client, statusesUrl);
        var renamed = statuses.Single(item => item.Id == status.Id);
        renamed.Name.Should().Be("Reviewed");
        renamed.IsCompleted.Should().BeTrue();
        var persisted = await GetJsonAsync<GetTaskDetailsResponse>(client, $"/api/boards/{board.Id}/tasks/{task.Id}");
        persisted.IsCompleted.Should().BeTrue();
        persisted.CompletedAt.Should().Be(before.CompletedAt);
        persisted.Version.Should().Be(before.Version);
        var details = await GetJsonAsync<GetBoardDetailsResponse>(client, $"/api/projects/{project.Id}/boards/{board.Id}");
        details.Status.Should().Be(BoardStatus.Completed);
    }

    [Fact]
    public async Task StatusCompletion_ShouldRequireOwnerAndRejectStaleConfigurationWithoutChangingTasks()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var ownerClient = CreateClient(factory);
        using var memberClient = CreateClient(factory);
        var owner = await RegisterAsync(ownerClient);
        Authenticate(ownerClient, owner.Token);
        var member = await RegisterAsync(memberClient);
        Authenticate(memberClient, member.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(ownerClient, "/api/projects", new CreateProjectRequest("Project", "Completion authorization"));
        (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/members", new AddProjectMemberRequest(member.UserId))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var board = await PostJsonAsync<CreateBoardResponse>(ownerClient, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, null, null));
        var column = await PostJsonAsync<CreateColumnResponse>(ownerClient, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Tasks"));
        var url = $"/api/boards/{board.Id}/statuses";
        (await memberClient.PostAsJsonAsync(url, new CreateStatusRequest("Done", true))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var status = await PostJsonAsync<CreateStatusResponse>(ownerClient, url, new CreateStatusRequest("Done", true));
        var task = await PostJsonAsync<CreateTaskResponse>(ownerClient, $"/api/boards/{board.Id}/tasks",
            new CreateTaskRequest(column.Id, "Task", null, null, 1, status.Id, DateTime.UtcNow.Date.AddDays(1)));
        var before = await GetJsonAsync<GetTaskDetailsResponse>(ownerClient, $"/api/boards/{board.Id}/tasks/{task.Id}");
        (await memberClient.PutAsJsonAsync($"{url}/{status.Id}", new UpdateStatusRequest(status.Name, status.Version, false)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ownerClient.PutAsJsonAsync($"{url}/{status.Id}", new UpdateStatusRequest("Reviewed", status.Version, true)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ownerClient.PutAsJsonAsync($"{url}/{status.Id}", new UpdateStatusRequest("Reviewed", status.Version, false)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        var persisted = await GetJsonAsync<GetTaskDetailsResponse>(ownerClient, $"/api/boards/{board.Id}/tasks/{task.Id}");
        persisted.IsCompleted.Should().BeTrue();
        persisted.CompletedAt.Should().Be(before.CompletedAt);
        persisted.Version.Should().Be(task.Version);
    }
}
