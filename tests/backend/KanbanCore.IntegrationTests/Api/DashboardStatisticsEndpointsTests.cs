using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes;
using KanbanCore.Application.Features.Me.GetDashboardStatistics;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardStatisticsEndpointsTests : ApiEndpointTestBase
{
    private const string StatisticsEndpoint = "/api/me/dashboard/statistics";

    public DashboardStatisticsEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task GetStatistics_ShouldRequireAuthenticationAndUseOnlyTheSessionAccount()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);

        using var anonymous = await client.GetAsync(StatisticsEndpoint);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        var otherProject = new Project("Other project", "Private project", other.UserId);
        AddTask(AddBoard(otherProject, "Board"), StatusOutcome.Completed, other.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(otherProject);
            await db.SaveChangesAsync();
        }

        Authenticate(client, other.Token);
        (await GetJsonAsync<DashboardStatisticsDto>(client, StatisticsEndpoint))
            .Should().Be(new DashboardStatisticsDto(1, 1, 1, 1));

        Authenticate(client, requester.Token);
        var statistics = await GetJsonAsync<JsonElement>(client, $"{StatisticsEndpoint}?userId={other.UserId}");
        statistics.GetProperty("totalProjects").GetInt64().Should().Be(0);
        statistics.GetProperty("ownedProjects").GetInt64().Should().Be(0);
        statistics.GetProperty("assignedTasks").GetInt64().Should().Be(0);
        statistics.GetProperty("completedTasks").GetInt64().Should().Be(0);
    }

    [Fact]
    public async Task GetStatistics_ShouldCountActiveMembershipsAndFilterTasksAtEveryLevel()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        Authenticate(client, user.Token);

        var owned = new Project("Owned", "Active owned project", user.UserId);
        var board = AddBoard(owned, "Active board");
        AddTask(board, StatusOutcome.None, user.UserId);
        AddTask(board, StatusOutcome.Completed, user.UserId);
        AddTask(board, StatusOutcome.Cancelled, user.UserId);
        AddTask(board, StatusOutcome.Rejected, user.UserId);
        AddTask(board, StatusOutcome.Completed, user.UserId).SetActiveState(false);
        AddTask(board, StatusOutcome.Completed, other.UserId);
        AddTask(board, StatusOutcome.Completed, null);

        var inactiveBoard = AddBoard(owned, "Inactive board");
        AddTask(inactiveBoard, StatusOutcome.Completed, user.UserId);
        inactiveBoard.Deactivate();

        var inactive = new Project("Inactive", "Inactive owned project", user.UserId);
        AddTask(AddBoard(inactive, "Still active board"), StatusOutcome.Completed, user.UserId);
        inactive.Deactivate();

        var shared = new Project("Shared", "Current membership", other.UserId);
        shared.AddMember(user.UserId);
        AddTask(AddBoard(shared, "Shared board"), StatusOutcome.Completed, user.UserId);

        var former = new Project("Former", "Removed membership", other.UserId);
        former.AddMember(user.UserId);
        AddTask(AddBoard(former, "Former board"), StatusOutcome.Completed, user.UserId);
        former.RemoveMember(user.UserId);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(owned, inactive, shared, former);
            await db.SaveChangesAsync();
        }

        (await GetJsonAsync<DashboardStatisticsDto>(client, StatisticsEndpoint))
            .Should().Be(new DashboardStatisticsDto(3, 2, 5, 2));
    }

    [Fact]
    public async Task GetStatistics_ShouldReflectReassignmentReopeningOwnershipTransferAndMemberRemoval()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var ownerClient = CreateClient(factory);
        using var memberClient = CreateClient(factory);
        var owner = await RegisterAsync(ownerClient);
        var member = await RegisterAsync(memberClient);
        Authenticate(ownerClient, owner.Token);
        Authenticate(memberClient, member.Token);

        var project = new Project("Shared", "Transferable project", owner.UserId);
        project.AddMember(member.UserId);
        var board = AddBoard(project, "Work");
        var task = AddTask(board, StatusOutcome.Completed, owner.UserId);
        var open = board.AddStatus("Open");
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync();
        }

        var taskEndpoint = $"/api/boards/{board.Id}/tasks/{task.Id}";
        var projectEndpoint = $"/api/projects/{project.Id}";
        await AssertStatisticsAsync(ownerClient, new(1, 1, 1, 1));
        await AssertStatisticsAsync(memberClient, new(1, 0, 0, 0));

        await UpdateTaskAsync(member.UserId, task.StatusId);
        await AssertStatisticsAsync(ownerClient, new(1, 1, 0, 0));
        await AssertStatisticsAsync(memberClient, new(1, 0, 1, 1));

        await UpdateTaskAsync(member.UserId, open.Id);
        await AssertStatisticsAsync(memberClient, new(1, 0, 1, 0));

        await UpdateTaskAsync(owner.UserId, open.Id);
        using var transfer = await ownerClient.PostAsJsonAsync(
            $"{projectEndpoint}/transfer-owner", new TransferProjectOwnerRequest(member.UserId));
        transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertStatisticsAsync(ownerClient, new(1, 0, 1, 0));
        await AssertStatisticsAsync(memberClient, new(1, 1, 0, 0));

        using var removal = await memberClient.DeleteAsync($"{projectEndpoint}/members/{owner.UserId}");
        removal.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertStatisticsAsync(ownerClient, new(0, 0, 0, 0));

        async Task UpdateTaskAsync(string assigneeId, Guid statusId)
        {
            var current = await GetJsonAsync<GetTaskDetailsResponse>(ownerClient, taskEndpoint);
            var update = new UpdateTaskRequest(
                current.Title, current.Description, assigneeId, statusId, current.DueDate, current.Version);
            using var response = await ownerClient.PutAsJsonAsync(taskEndpoint, update);
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
    }

    [Fact]
    public async Task GetStatistics_ShouldKeepCountsConsistentWhenMembershipChangesDuringRead()
    {
        const string memberId = "dashboard-member";
        var project = new Project("Shared", "Project with a former member", "dashboard-owner");
        project.AddMember(memberId);
        AddTask(AddBoard(project, "Work"), StatusOutcome.Completed, memberId);
        project.RemoveMember(memberId);

        await using var writer = CreateKanbanDbContext();
        writer.Projects.Add(project);
        await writer.SaveChangesAsync();

        // Commit the membership change after PostgreSQL executes the first dashboard read.
        var interceptor = new AfterFirstRead(async ct =>
        {
            project.RejoinMember(memberId);
            await writer.SaveChangesAsync(ct);
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString)
            .AddInterceptors(interceptor)
            .Options;
        await using var reader = new KanbanDbContext(options);
        var repository = new DashboardStatisticsRepository(reader);

        (await repository.GetForUserAsync(memberId, CancellationToken.None))
            .Should().Be(new DashboardStatisticsDto(0, 0, 0, 0));
        (await repository.GetForUserAsync(memberId, CancellationToken.None))
            .Should().Be(new DashboardStatisticsDto(1, 0, 1, 1));
    }

    [Fact]
    public async Task GetProjectOutcomes_ShouldCountEligibleTasksAcrossActiveBoardsRegardlessOfAssignee()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var member = await RegisterAsync(client);
        var owner = await RegisterAsync(client);
        Authenticate(client, member.Token);

        var selected = new Project("Selected", "Shared project", owner.UserId);
        selected.AddMember(member.UserId);
        var board = AddBoard(selected, "Work");
        AddTask(board, StatusOutcome.None, null);
        AddTask(board, StatusOutcome.Completed, member.UserId);
        AddTask(board, StatusOutcome.Completed, owner.UserId);
        AddTask(board, StatusOutcome.Completed, null);
        AddTask(board, StatusOutcome.Completed, member.UserId).SetActiveState(false);

        var secondBoard = AddBoard(selected, "More work");
        AddTask(secondBoard, StatusOutcome.Cancelled, null);
        AddTask(secondBoard, StatusOutcome.Cancelled, null);
        AddTask(secondBoard, StatusOutcome.Rejected, null);
        AddTask(secondBoard, StatusOutcome.Rejected, null);
        AddTask(secondBoard, StatusOutcome.Rejected, null);
        AddTask(secondBoard, StatusOutcome.Rejected, null);

        var inactiveBoard = AddBoard(selected, "Inactive board");
        AddTask(inactiveBoard, StatusOutcome.Completed, null);
        inactiveBoard.Deactivate();

        var other = new Project("Other", "Another accessible project", member.UserId);
        AddTask(AddBoard(other, "Other work"), StatusOutcome.Completed, null);
        var empty = new Project("Empty", "Project without eligible work", member.UserId);
        AddTask(AddBoard(empty, "Inactive task only"), StatusOutcome.Completed, null).SetActiveState(false);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(selected, other, empty);
            await db.SaveChangesAsync();
        }

        var outcomes = await GetJsonAsync<JsonElement>(client, ProjectOutcomesEndpoint(selected.Id));
        outcomes.GetProperty("unfinished").GetInt64().Should().Be(1);
        outcomes.GetProperty("completed").GetInt64().Should().Be(3);
        outcomes.GetProperty("cancelled").GetInt64().Should().Be(2);
        outcomes.GetProperty("rejected").GetInt64().Should().Be(4);
        outcomes.GetProperty("totalTasks").GetInt64().Should().Be(10);

        var emptyOutcomes = await GetJsonAsync<JsonElement>(client, ProjectOutcomesEndpoint(empty.Id));
        foreach (var field in new[] { "unfinished", "completed", "cancelled", "rejected", "totalTasks" })
            emptyOutcomes.GetProperty(field).GetInt64().Should().Be(0);
    }

    [Fact]
    public async Task GetProjectOutcomes_ShouldRequireActiveMembershipAndHideInaccessibleProjects()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var member = await RegisterAsync(client);
        var owner = await RegisterAsync(client);

        var inactive = new Project("Inactive", "Shared inactive project", owner.UserId);
        inactive.AddMember(member.UserId);
        AddTask(AddBoard(inactive, "Work"), StatusOutcome.Completed, null);
        inactive.Deactivate();

        var unrelated = new Project("Unrelated", "Private active project", owner.UserId);
        AddTask(AddBoard(unrelated, "Work"), StatusOutcome.Completed, null);

        var former = new Project("Former", "Project with a removed member", owner.UserId);
        former.AddMember(member.UserId);
        AddTask(AddBoard(former, "Work"), StatusOutcome.Completed, null);
        former.RemoveMember(member.UserId);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(inactive, unrelated, former);
            await db.SaveChangesAsync();
        }

        using var anonymous = await client.GetAsync(ProjectOutcomesEndpoint(inactive.Id));
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        Authenticate(client, member.Token);
        using var malformed = await client.GetAsync("/api/me/dashboard/projects/invalid/outcomes");
        malformed.StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var emptyId = await client.GetAsync(ProjectOutcomesEndpoint(Guid.Empty));
        emptyId.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        foreach (var id in new[] { unrelated.Id, former.Id, Guid.NewGuid() })
            await AssertProjectOutcomesErrorAsync(id, HttpStatusCode.NotFound, "Project not found.");

        await AssertProjectOutcomesErrorAsync(inactive.Id, HttpStatusCode.NotFound, "Project not found.");

        // Deactivation ends non-owner memberships. The owner remains an active member.
        Authenticate(client, owner.Token);
        await AssertProjectOutcomesErrorAsync(inactive.Id, HttpStatusCode.Conflict, "Project is inactive.");

        async Task AssertProjectOutcomesErrorAsync(Guid id, HttpStatusCode statusCode, string message)
        {
            using var response = await client.GetAsync(ProjectOutcomesEndpoint(id));
            response.StatusCode.Should().Be(statusCode);
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            error.EnumerateObject().Select(property => property.Name).Should().Equal("error");
            error.GetProperty("error").GetString().Should().Be(message);
        }
    }

    [Fact]
    public async Task GetProjectOutcomes_ShouldReflectCurrentOutcomeAndIgnoreReassignment()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        Authenticate(client, owner.Token);

        var project = new Project("Shared", "Project with a completed task", owner.UserId);
        project.AddMember(member.UserId);
        var board = AddBoard(project, "Work");
        var task = AddTask(board, StatusOutcome.Completed, owner.UserId);
        var open = board.AddStatus("Open");
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync();
        }

        var taskEndpoint = $"/api/boards/{board.Id}/tasks/{task.Id}";
        var outcomesEndpoint = ProjectOutcomesEndpoint(project.Id);
        (await GetJsonAsync<DashboardProjectOutcomesDto>(client, outcomesEndpoint))
            .Should().Be(new DashboardProjectOutcomesDto(0, 1, 0, 0));

        await UpdateTaskAsync(member.UserId, task.StatusId);
        (await GetJsonAsync<DashboardProjectOutcomesDto>(client, outcomesEndpoint))
            .Should().Be(new DashboardProjectOutcomesDto(0, 1, 0, 0));

        await UpdateTaskAsync(member.UserId, open.Id);
        (await GetJsonAsync<DashboardProjectOutcomesDto>(client, outcomesEndpoint))
            .Should().Be(new DashboardProjectOutcomesDto(1, 0, 0, 0));

        async Task UpdateTaskAsync(string assigneeId, Guid statusId)
        {
            var current = await GetJsonAsync<GetTaskDetailsResponse>(client, taskEndpoint);
            var update = new UpdateTaskRequest(
                current.Title, current.Description, assigneeId, statusId, current.DueDate, current.Version);
            using var response = await client.PutAsJsonAsync(taskEndpoint, update);
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
    }

    private static string ProjectOutcomesEndpoint(Guid projectId)
    {
        return $"/api/me/dashboard/projects/{projectId}/outcomes";
    }

    private static async Task AssertStatisticsAsync(HttpClient client, DashboardStatisticsDto expected)
    {
        (await GetJsonAsync<DashboardStatisticsDto>(client, StatisticsEndpoint)).Should().Be(expected);
    }

    private static Board AddBoard(Project project, string name)
    {
        var board = new Board(project.Id, name);
        project.Boards.Add(board);
        board.AddColumn("Work");
        return board;
    }

    private static TaskItem AddTask(Board board, StatusOutcome outcome, string? assigneeId)
    {
        var order = board.TaskItems.Count + 1;
        var status = board.AddStatus($"Status {order}", outcome);
        var task = new TaskItem(
            board.Id, board.Columns.Single().Id, status.Id, $"Task {order}", order,
            DateTime.UtcNow.Date.AddDays(1), assigneeUserId: assigneeId);
        task.ApplyStatusOutcome(status, StatusOutcome.None);
        board.TaskItems.Add(task);
        return task;
    }

    private sealed class AfterFirstRead(Func<CancellationToken, Task> onRead) : DbCommandInterceptor
    {
        private bool _hasRun;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (!_hasRun)
            {
                _hasRun = true;
                await onRead(cancellationToken);
            }

            return result;
        }
    }
}
