using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Tasks.ActiveState;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class StatusOutcomeEndpointsTests : ApiEndpointTestBase
{
    public StatusOutcomeEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task Outcomes_ShouldExposeDistinctTerminalResultsAndFinalizeMixedBoards()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        var project = await PostJsonAsync<CreateProjectResponse>(client, "/api/projects", new CreateProjectRequest("Project", "Outcomes"));
        var board = await PostJsonAsync<CreateBoardResponse>(client, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, null, null));
        var column = await PostJsonAsync<CreateColumnResponse>(client, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Tasks"));
        var statusesUrl = $"/api/boards/{board.Id}/statuses";
        var tasksUrl = $"/api/boards/{board.Id}/tasks";
        var summaryUrl = $"/api/projects/{project.Id}/boards/{board.Id}/workspace-summary";
        (await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(client, summaryUrl)).Status.Should().Be(BoardStatus.Pending);
        var statuses = new Dictionary<StatusOutcome, CreateStatusResponse>();
        var tasks = new Dictionary<StatusOutcome, CreateTaskResponse>();
        foreach (var outcome in Enum.GetValues<StatusOutcome>()) {
            var status = await PostJsonAsync<CreateStatusResponse>(client, statusesUrl, new CreateStatusRequest(outcome.ToString(), outcome));
            status.Outcome.Should().Be(outcome);
            statuses[outcome] = status;
            var task = await PostJsonAsync<CreateTaskResponse>(client, tasksUrl,
                new CreateTaskRequest(column.Id, outcome.ToString(), null, null, tasks.Count + 1, status.Id, DateTime.UtcNow));
            task.Outcome.Should().Be(outcome);
            task.FinishedAt.HasValue.Should().Be(outcome != StatusOutcome.None);
            tasks[outcome] = task;
        }
        (await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(client, summaryUrl)).Status.Should().Be(BoardStatus.Pending);
        var open = tasks[StatusOutcome.None];
        (await client.PatchAsJsonAsync($"{tasksUrl}/{open.Id}/active-state", new UpdateTaskActiveStateRequest(false, open.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var finished = await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(client, summaryUrl);
        finished.Status.Should().Be(BoardStatus.Finished);
        finished.FinishedAt.Should().NotBeNull();

        var cancelledAgain = await PostJsonAsync<CreateStatusResponse>(client, statusesUrl, new CreateStatusRequest("Another cancellation", StatusOutcome.Cancelled));
        var completed = tasks[StatusOutcome.Completed];
        var beforeChange = DateTime.UtcNow;
        (await client.PutAsJsonAsync($"{tasksUrl}/{completed.Id}", new UpdateTaskRequest(completed.Title, completed.Description, null,
            statuses[StatusOutcome.Cancelled].Id, completed.DueDate, completed.Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var changed = await GetJsonAsync<GetTaskDetailsResponse>(client, $"{tasksUrl}/{completed.Id}");
        changed.Outcome.Should().Be(StatusOutcome.Cancelled);
        changed.FinishedAt.Should().BeOnOrAfter(beforeChange);
        (await client.PutAsJsonAsync($"{tasksUrl}/{changed.Id}", new UpdateTaskRequest(changed.Title, changed.Description, null,
            cancelledAgain.Id, changed.DueDate, changed.Version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetJsonAsync<GetTaskDetailsResponse>(client, $"{tasksUrl}/{changed.Id}")).FinishedAt.Should().Be(changed.FinishedAt);
        (await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(client, summaryUrl)).FinishedAt.Should().Be(finished.FinishedAt);

        foreach (var invalid in new object[] { 99, -1, "Unknown" }) {
            (await client.PostAsJsonAsync(statusesUrl, new { name = "Invalid", outcome = invalid })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await client.PutAsJsonAsync($"{statusesUrl}/{cancelledAgain.Id}", new { name = cancelledAgain.Name, version = cancelledAgain.Version, outcome = invalid }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        (await client.PutAsJsonAsync($"{statusesUrl}/{cancelledAgain.Id}", new UpdateStatusRequest(cancelledAgain.Name, cancelledAgain.Version, StatusOutcome.None)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetJsonAsync<GetTaskDetailsResponse>(client, $"{tasksUrl}/{changed.Id}")).FinishedAt.Should().BeNull();
        (await GetJsonAsync<GetBoardWorkspaceSummaryResponse>(client, summaryUrl)).Status.Should().Be(BoardStatus.Pending);
    }
}
