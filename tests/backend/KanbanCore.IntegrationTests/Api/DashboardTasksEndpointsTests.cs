using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardTasksEndpointsTests : ApiEndpointTestBase
{
    private const string TasksEndpoint = "/api/me/dashboard/tasks";
    private static readonly DateTime Deadline = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

    public DashboardTasksEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task GetTasks_ShouldFilterAndSortBeforeLimitingAndReturnOnlyPreviewFields()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);

        var project = new Project("Project", "Project with assigned work", user.UserId);
        var board = AddBoard(project, "Work");
        var open = board.AddStatus("Open");
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var completed = AddTask(board, done, user.UserId, Deadline.AddDays(-1));
        var later = AddTask(board, open, user.UserId, Deadline.AddDays(1));
        var tied = Enumerable.Range(0, 10)
            .Select(_ => AddTask(board, open, user.UserId, Deadline))
            .ToArray();
        var newer = AddTask(board, open, user.UserId, Deadline);
        var updatedAt = Deadline.AddDays(-2);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            foreach (var task in board.TaskItems)
                db.Entry(task).Property(item => item.CreatedAt).CurrentValue = updatedAt.AddDays(-1);
            foreach (var task in tied)
                db.Entry(task).Property(item => item.UpdatedAt).CurrentValue = updatedAt;

            db.Entry(newer).Property(item => item.UpdatedAt).CurrentValue = updatedAt.AddHours(1);
            db.Entry(later).Property(item => item.UpdatedAt).CurrentValue = updatedAt.AddHours(2);
            await db.SaveChangesAsync();
        }

        var json = await GetJsonAsync<JsonElement[]>(client, TasksEndpoint);
        var preview = json.Select(task => task.Deserialize<DashboardTaskDto>(JsonOptions)!).ToArray();
        var expected = new[] { newer.Id }.Concat(tied.Select(task => task.Id).Order()).ToArray();
        preview.Select(task => task.TaskId).Should().Equal(expected.Take(10));
        preview[0].Should().Be(new DashboardTaskDto(
            newer.Id, project.Id, board.Id, open.Id, newer.Title, project.Name, board.Name,
            open.Name, StatusOutcome.None, Deadline, updatedAt.AddHours(1)));
        json[0].EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "taskId", "projectId", "boardId", "statusId", "title", "projectName",
            "boardName", "statusName", "outcome", "dueDate", "updatedAt");

        var all = await GetJsonAsync<DashboardTaskDto[]>(client, $"{TasksEndpoint}?outcome=all");
        all.Select(task => task.TaskId).Should().Equal(new[] { completed.Id }.Concat(expected.Take(9)));
    }

    [Fact]
    public async Task GetTasks_ShouldRequireActiveAssignmentAndMembershipAndFilterCurrentOutcomes()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        var owner = await RegisterAsync(client);
        Authenticate(client, user.Token);

        var shared = new Project("Shared", "Active membership", owner.UserId);
        shared.AddMember(user.UserId);
        var board = AddBoard(shared, "Work");
        var open = board.AddStatus("Open");
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var cancelledStatus = board.AddStatus("Cancelled", StatusOutcome.Cancelled);
        var rejectedStatus = board.AddStatus("Rejected", StatusOutcome.Rejected);
        var unfinished = AddTask(board, open, user.UserId, Deadline);
        var completed = AddTask(board, done, user.UserId, Deadline.AddDays(1));
        var cancelled = AddTask(board, cancelledStatus, user.UserId, Deadline.AddDays(2));
        var rejected = AddTask(board, rejectedStatus, user.UserId, Deadline.AddDays(3));
        AddTask(board, done, user.UserId, Deadline).SetActiveState(false);
        AddTask(board, done, owner.UserId, Deadline);
        AddTask(board, done, null, Deadline);

        var inactiveBoard = AddBoard(shared, "Inactive board");
        AddTask(inactiveBoard, inactiveBoard.AddStatus("Open"), user.UserId, Deadline);
        inactiveBoard.Deactivate();

        var inactiveProject = new Project("Inactive project", "Owner membership stays active", user.UserId);
        var boardInInactiveProject = AddBoard(inactiveProject, "Still active board");
        AddTask(boardInInactiveProject, boardInInactiveProject.AddStatus("Open"), user.UserId, Deadline);
        inactiveProject.Deactivate();

        var former = new Project("Former project", "Inactive former membership", owner.UserId);
        former.AddMember(user.UserId);
        var formerBoard = AddBoard(former, "Former board");
        AddTask(formerBoard, formerBoard.AddStatus("Open"), user.UserId, Deadline);
        former.RemoveMember(user.UserId);

        var nonMemberProject = new Project("Private project", "No membership", owner.UserId);
        var privateBoard = AddBoard(nonMemberProject, "Private board");
        AddTask(privateBoard, privateBoard.AddStatus("Open"), user.UserId, Deadline);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(shared, inactiveProject, former, nonMemberProject);
            await db.SaveChangesAsync();
        }

        await AssertOutcomeAsync("Unfinished", unfinished.Id, StatusOutcome.None);
        await AssertOutcomeAsync("Completed", completed.Id, StatusOutcome.Completed);
        await AssertOutcomeAsync("Cancelled", cancelled.Id, StatusOutcome.Cancelled);
        await AssertOutcomeAsync("Rejected", rejected.Id, StatusOutcome.Rejected);
        var all = await GetJsonAsync<DashboardTaskDto[]>(client, $"{TasksEndpoint}?outcome=All");
        all.Select(task => task.TaskId).Should().Equal(unfinished.Id, completed.Id, cancelled.Id, rejected.Id);

        async Task AssertOutcomeAsync(string filter, Guid taskId, StatusOutcome outcome)
        {
            var tasks = await GetJsonAsync<DashboardTaskDto[]>(client, $"{TasksEndpoint}?outcome={filter}");
            tasks.Should().ContainSingle().Which.Should().Match<DashboardTaskDto>(
                task => task.TaskId == taskId && task.Outcome == outcome);
        }
    }

    [Fact]
    public async Task GetTasks_ShouldUseOnlyTheSessionAccountAndReflectReassignmentAndReopening()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var ownerClient = CreateClient(factory);
        using var memberClient = CreateClient(factory);
        using var anonymous = await ownerClient.GetAsync(TasksEndpoint);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var owner = await RegisterAsync(ownerClient);
        var member = await RegisterAsync(memberClient);
        Authenticate(ownerClient, owner.Token);
        Authenticate(memberClient, member.Token);

        var project = new Project("Shared", "Reassignment project", owner.UserId);
        project.AddMember(member.UserId);
        var board = AddBoard(project, "Work");
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var open = board.AddStatus("Open");
        var task = AddTask(board, done, owner.UserId, Deadline);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync();
        }

        var completedEndpoint = $"{TasksEndpoint}?outcome=completed";
        (await GetJsonAsync<DashboardTaskDto[]>(ownerClient, completedEndpoint))
            .Should().ContainSingle().Which.TaskId.Should().Be(task.Id);
        (await GetJsonAsync<DashboardTaskDto[]>(memberClient, $"{completedEndpoint}&userId={owner.UserId}"))
            .Should().BeEmpty();

        var taskEndpoint = $"/api/boards/{board.Id}/tasks/{task.Id}";
        await UpdateTaskAsync(done.Id);
        (await GetJsonAsync<DashboardTaskDto[]>(ownerClient, completedEndpoint)).Should().BeEmpty();
        (await GetJsonAsync<DashboardTaskDto[]>(memberClient, completedEndpoint))
            .Should().ContainSingle().Which.TaskId.Should().Be(task.Id);

        await UpdateTaskAsync(open.Id);
        (await GetJsonAsync<DashboardTaskDto[]>(memberClient, completedEndpoint)).Should().BeEmpty();
        (await GetJsonAsync<DashboardTaskDto[]>(memberClient, TasksEndpoint))
            .Should().ContainSingle().Which.Outcome.Should().Be(StatusOutcome.None);

        async Task UpdateTaskAsync(Guid statusId)
        {
            var current = await GetJsonAsync<GetTaskDetailsResponse>(ownerClient, taskEndpoint);
            var update = new UpdateTaskRequest(
                current.Title, current.Description, member.UserId, statusId, current.DueDate, current.Version);
            using var response = await ownerClient.PutAsJsonAsync(taskEndpoint, update);
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
    }

    [Theory]
    [InlineData("?outcome=unknown")]
    [InlineData("?outcome=1")]
    [InlineData("?outcome=")]
    [InlineData("?outcome=&request.source=dashboard")]
    public async Task GetTasks_ShouldRejectInvalidOutcomeFilters(string query)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);

        using var response = await client.GetAsync($"{TasksEndpoint}{query}");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        error.GetProperty("error").GetString().Should().Contain("Outcome must be");
    }

    private static Board AddBoard(Project project, string name)
    {
        var board = new Board(project.Id, name);
        project.Boards.Add(board);
        board.AddColumn("Work");
        return board;
    }

    private static TaskItem AddTask(Board board, Status status, string? assigneeId, DateTime dueDate)
    {
        var order = board.TaskItems.Count + 1;
        var task = new TaskItem(
            board.Id, board.Columns.Single().Id, status.Id, $"Task {order}", order,
            dueDate, assigneeUserId: assigneeId);
        task.ApplyStatusOutcome(status, StatusOutcome.None);
        board.TaskItems.Add(task);
        return task;
    }
}
