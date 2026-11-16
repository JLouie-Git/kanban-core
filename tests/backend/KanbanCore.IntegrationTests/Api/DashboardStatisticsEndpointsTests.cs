using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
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
