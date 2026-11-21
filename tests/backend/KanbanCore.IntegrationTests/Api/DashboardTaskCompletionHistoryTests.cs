using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Me.GetDashboardTaskCompletionHistory;
using KanbanCore.Application.Features.Tasks.GetDetails;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardTaskCompletionHistoryTests : ApiEndpointTestBase
{
    private const string Endpoint = "/api/me/dashboard/tasks/completion-history";
    private static readonly DateTimeOffset Now = new(2026, 2, 15, 1, 0, 0, TimeSpan.Zero);

    public DashboardTaskCompletionHistoryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(HistoryDateRange.Last30Days, 2026, 1, 17, 30, 29)]
    [InlineData(HistoryDateRange.CurrentYear, 2026, 1, 1, 12, 1)]
    [InlineData(HistoryDateRange.Past5Years, 2022, 1, 1, 5, 4)]
    public async Task GetHistory_ShouldGroupAndZeroFillAtUtcBoundaries(
        HistoryDateRange range, int year, int month, int day, int periodCount, int lastCountedPeriod)
    {
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString) { Timezone = "America/Los_Angeles" };
        await using var baseFactory = new KanbanApiFactory(connection.ConnectionString);
        await using var factory = WithFixedClock(baseFactory);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);

        var startUtc = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
        var countEndUtc = PeriodStart(lastCountedPeriod + 1);
        var project = new Project("Project", "UTC boundaries", user.UserId);
        var board = AddBoard(project);
        DateTime[] completionDates =
        [
            startUtc.AddSeconds(-1),
            startUtc,
            startUtc.AddHours(1),
            PeriodStart(1).AddHours(1),
            countEndUtc.AddSeconds(-1),
            countEndUtc
        ];

        await using (var db = CreateKanbanDbContext())
        {
            var completed = board.AddStatus("Done", StatusOutcome.Completed);
            foreach (var _ in completionDates)
                AddTask(board, completed, user.UserId);

            db.Projects.Add(project);
            foreach (var (task, completionDate) in board.TaskItems.Zip(completionDates))
                db.Entry(task).Property(item => item.FinishedAt).CurrentValue = completionDate;
            await db.SaveChangesAsync();
        }

        var history = await GetJsonAsync<DashboardTaskCompletionHistoryDto>(client, $"{Endpoint}?range={range}");
        history.Range.Should().Be(range);
        var expected = Enumerable.Range(0, periodCount).Select(index =>
        {
            var count = index <= 1 ? 1L : 0L;
            if (index == 0 || index == lastCountedPeriod)
                count++;

            return new HistoryPeriodDto(DateOnly.FromDateTime(PeriodStart(index)), count);
        });
        history.Periods.Should().Equal(expected);

        DateTime PeriodStart(int index) => range switch
        {
            HistoryDateRange.Last30Days => startUtc.AddDays(index),
            HistoryDateRange.CurrentYear => startUtc.AddMonths(index),
            _ => startUtc.AddYears(index)
        };
    }

    [Fact]
    public async Task GetHistory_ShouldRequireAuthenticationAndDefaultToZeroFilledCurrentYearForCaller()
    {
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = WithFixedClock(baseFactory);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var anonymous = await client.GetAsync(Endpoint);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        var project = new Project("Private project", "Other user's completions", other.UserId);
        var board = AddBoard(project);
        var task = AddTask(board, board.AddStatus("Done", StatusOutcome.Completed), other.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            db.Entry(task).Property(item => item.FinishedAt).CurrentValue = Now.UtcDateTime;
            await db.SaveChangesAsync();
        }

        Authenticate(client, other.Token);
        var otherHistory = await GetJsonAsync<DashboardTaskCompletionHistoryDto>(client, Endpoint);
        otherHistory.Periods.Should().ContainSingle(period => period.Count == 1);

        Authenticate(client, requester.Token);
        using var response = await client.GetAsync($"{Endpoint}?userId={other.UserId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var history = await response.Content.ReadFromJsonAsync<DashboardTaskCompletionHistoryDto>(JsonOptions);
        history!.Range.Should().Be(HistoryDateRange.CurrentYear);
        history.Periods.Should().Equal(Enumerable.Range(1, 12).Select(month =>
            new HistoryPeriodDto(new DateOnly(Now.Year, month, 1), 0)));
    }

    [Fact]
    public async Task GetHistory_ShouldOnlyCountActiveCompletedAssignmentsWithATimestampAndActiveMembership()
    {
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = WithFixedClock(baseFactory);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var user = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        Authenticate(client, user.Token);

        var owned = new Project("Owned", "Current assignments", user.UserId);
        var board = AddBoard(owned);
        var completed = board.AddStatus("Done", StatusOutcome.Completed);
        AddTask(board, completed, user.UserId);
        AddTask(board, completed, other.UserId);
        AddTask(board, completed, null);
        AddTask(board, completed, user.UserId).SetActiveState(false);
        var missingTimestamp = AddTask(board, completed, user.UserId);
        AddTask(board, board.AddStatus("Cancelled", StatusOutcome.Cancelled), user.UserId);
        AddTask(board, board.AddStatus("Rejected", StatusOutcome.Rejected), user.UserId);
        AddTask(board, board.AddStatus("Open"), user.UserId);

        var inactiveBoard = AddBoard(owned, "Inactive board");
        AddTask(inactiveBoard, inactiveBoard.AddStatus("Done", StatusOutcome.Completed), user.UserId);
        inactiveBoard.Deactivate();

        var inactiveProject = new Project("Inactive", "Inactive project", user.UserId);
        var boardInInactiveProject = AddBoard(inactiveProject);
        AddTask(boardInInactiveProject, boardInInactiveProject.AddStatus("Done", StatusOutcome.Completed), user.UserId);
        inactiveProject.Deactivate();

        var shared = new Project("Shared", "Current membership", other.UserId);
        shared.AddMember(user.UserId);
        var sharedBoard = AddBoard(shared);
        AddTask(sharedBoard, sharedBoard.AddStatus("Done", StatusOutcome.Completed), user.UserId);

        var former = new Project("Former", "Removed membership", other.UserId);
        former.AddMember(user.UserId);
        var formerBoard = AddBoard(former);
        AddTask(formerBoard, formerBoard.AddStatus("Done", StatusOutcome.Completed), user.UserId);
        former.RemoveMember(user.UserId);

        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(owned, inactiveProject, shared, former);
            foreach (var entry in db.ChangeTracker.Entries<TaskItem>())
                entry.Property(task => task.FinishedAt).CurrentValue = Now.UtcDateTime;
            db.Entry(missingTimestamp).Property(task => task.FinishedAt).CurrentValue = null;
            await db.SaveChangesAsync();
        }

        var history = await GetJsonAsync<DashboardTaskCompletionHistoryDto>(client, Endpoint);
        history.Periods.Where(period => period.Count != 0).Should()
            .Equal(new HistoryPeriodDto(new DateOnly(Now.Year, Now.Month, 1), 2));
    }

    [Fact]
    public async Task GetHistory_ShouldReflectReassignmentReopeningAndNewCompletionDate()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var ownerClient = CreateClient(factory);
        using var memberClient = CreateClient(factory);
        var owner = await RegisterAsync(ownerClient);
        var member = await RegisterAsync(memberClient);
        Authenticate(ownerClient, owner.Token);
        Authenticate(memberClient, member.Token);

        var project = new Project("Shared", "Reassignable tasks", owner.UserId);
        project.AddMember(member.UserId);
        var board = AddBoard(project);
        var completed = board.AddStatus("Done", StatusOutcome.Completed);
        var open = board.AddStatus("Open");
        var task = AddTask(board, completed, owner.UserId);
        var originalCompletion = DateTime.UtcNow.AddYears(-1);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            db.Entry(task).Property(item => item.FinishedAt).CurrentValue = originalCompletion;
            await db.SaveChangesAsync();
        }

        var taskEndpoint = $"/api/boards/{board.Id}/tasks/{task.Id}";
        var originalPeriod = new HistoryPeriodDto(new DateOnly(originalCompletion.Year, 1, 1), 1);
        await AssertNonEmptyPeriodsAsync(ownerClient, originalPeriod);
        await AssertNonEmptyPeriodsAsync(memberClient);

        await UpdateTaskAsync(completed.Id);
        await AssertNonEmptyPeriodsAsync(ownerClient);
        await AssertNonEmptyPeriodsAsync(memberClient, originalPeriod);

        await UpdateTaskAsync(open.Id);
        await AssertNonEmptyPeriodsAsync(memberClient);

        await UpdateTaskAsync(completed.Id);
        var current = await GetJsonAsync<GetTaskDetailsResponse>(ownerClient, taskEndpoint);
        current.FinishedAt.Should().NotBeNull();
        var newPeriod = new HistoryPeriodDto(new DateOnly(current.FinishedAt!.Value.Year, 1, 1), 1);
        newPeriod.Should().NotBe(originalPeriod);
        await AssertNonEmptyPeriodsAsync(memberClient, newPeriod);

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
    [InlineData("Last7Days")]
    [InlineData("1")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetHistory_ShouldRejectInvalidRange(string range)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);

        using var response = await client.GetAsync($"{Endpoint}?range={Uri.EscapeDataString(range)}");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        error.GetProperty("error").GetString().Should()
            .Be("Task completion range must be Last30Days, CurrentYear, or Past5Years.");
    }

    private static WebApplicationFactory<Program> WithFixedClock(KanbanApiFactory factory)
    {
        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedClock()))));
    }

    private static async Task AssertNonEmptyPeriodsAsync(HttpClient client, params HistoryPeriodDto[] expected)
    {
        var history = await GetJsonAsync<DashboardTaskCompletionHistoryDto>(
            client, $"{Endpoint}?range={HistoryDateRange.Past5Years}");
        history.Periods.Where(period => period.Count > 0).Should().Equal(expected);
    }

    private static Board AddBoard(Project project, string name = "Work")
    {
        var board = new Board(project.Id, name);
        project.Boards.Add(board);
        board.AddColumn("Work");
        return board;
    }

    private static TaskItem AddTask(Board board, Status status, string? assigneeId)
    {
        var order = board.TaskItems.Count + 1;
        var task = new TaskItem(
            board.Id, board.Columns.Single().Id, status.Id, $"Task {order}", order,
            DateTime.UtcNow.Date.AddDays(1), assigneeUserId: assigneeId);
        task.ApplyStatusOutcome(status, StatusOutcome.None);
        board.TaskItems.Add(task);
        return task;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
