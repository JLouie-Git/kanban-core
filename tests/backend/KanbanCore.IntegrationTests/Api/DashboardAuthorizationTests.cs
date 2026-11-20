using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Me.GetDashboardProjectLookup;
using KanbanCore.Application.Features.Me.GetDashboardProjectOutcomes;
using KanbanCore.Application.Features.Me.GetDashboardProjects;
using KanbanCore.Application.Features.Me.GetDashboardStatistics;
using KanbanCore.Application.Features.Me.GetDashboardTaskCompletionHistory;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardAuthorizationTests : ApiEndpointTestBase
{
    private const string DashboardEndpoint = "/api/me/dashboard";

    public DashboardAuthorizationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData("/api/admin/users/statistics")]
    [InlineData("/api/admin/projects/statistics")]
    [InlineData("/api/admin/users/registration-history")]
    [InlineData("/api/admin/projects/creation-history")]
    public async Task AdminAnalytics_ShouldRejectForgedPrivilegesAndRecheckRolesBeforeReturningCachedData(string endpoint)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var anonymous = await client.GetAsync(endpoint);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var user = await RegisterAsync(client);
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        await using var identity = CreateAppDbContext();
        var adminAccount = await identity.Users.SingleAsync(account => account.UserName == "Administrator");
        var forgedQuery = $"?userId={adminAccount.Id}&role=Admin&isAdmin=true";

        Authenticate(client, user.Token);
        await AssertErrorAsync(client, endpoint + forgedQuery, HttpStatusCode.Forbidden, "Unauthorized access.");

        Authenticate(client, admin.Token);
        using var authorized = await client.GetAsync(endpoint);
        authorized.StatusCode.Should().Be(HttpStatusCode.OK);

        // Retain the issued token and any warmed analytics cache while revoking the current role.
        var adminRole = await identity.Roles.SingleAsync(role => role.Name == "Admin");
        var assignment = await identity.UserRoles.SingleAsync(role =>
            role.UserId == adminAccount.Id && role.RoleId == adminRole.Id);
        identity.UserRoles.Remove(assignment);
        await identity.SaveChangesAsync();

        await AssertErrorAsync(client, endpoint, HttpStatusCode.Forbidden, "Unauthorized access.");
        using var personal = await client.GetAsync($"{DashboardEndpoint}/statistics");
        personal.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("membership", false)]
    [InlineData("project", false)]
    [InlineData("board", false)]
    [InlineData("task", false)]
    [InlineData("membership", true)]
    [InlineData("project", true)]
    [InlineData("board", true)]
    [InlineData("task", true)]
    public async Task PersonalDashboards_ShouldReflectDeactivationAndReactivationWithoutANewToken(string change, bool isAdmin)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        if (isAdmin)
        {
            await using var identity = CreateAppDbContext();
            var adminRole = await identity.Roles.SingleAsync(role => role.Name == "Admin");
            identity.UserRoles.Add(new IdentityUserRole<string> { UserId = requester.UserId, RoleId = adminRole.Id });
            await identity.SaveChangesAsync();
            var adminSession = await LoginAsync(client, requester.Email, Password);
            requester = requester with { Token = adminSession.Token };
        }
        Authenticate(client, requester.Token);

        var isOwner = change != "membership";
        var project = new Project("Visible project", "Dashboard authorization", isOwner ? requester.UserId : other.UserId);
        if (!isOwner) project.AddMember(requester.UserId);
        var board = new Board(project.Id, "Private board");
        project.Boards.Add(board);
        var column = board.AddColumn("Work");
        var done = board.AddStatus("Done", StatusOutcome.Completed);
        var task = new TaskItem(board.Id, column.Id, done.Id, "Private task", 1,
            DateTime.UtcNow.Date.AddDays(1), assigneeUserId: requester.UserId);
        task.ApplyStatusOutcome(done, StatusOutcome.None);
        board.TaskItems.Add(task);
        var privateProject = new Project("Other user's private project", "Restricted", other.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(project, privateProject);
            await db.SaveChangesAsync();
        }

        // These unbound identifiers must never replace the authenticated identity or resource scope.
        var forgedQuery = $"userId={other.UserId}&projectId={privateProject.Id}&taskId={Guid.NewGuid()}&isAdmin=true";
        var statisticsEndpoint = $"{DashboardEndpoint}/statistics?{forgedQuery}";
        var projectsEndpoint = $"{DashboardEndpoint}/projects?{forgedQuery}";
        var lookupEndpoint = $"{DashboardEndpoint}/projects/lookup?{forgedQuery}";
        var tasksEndpoint = $"{DashboardEndpoint}/tasks?outcome=all&{forgedQuery}";
        var historyEndpoint = $"{DashboardEndpoint}/tasks/completion-history?range=Past5Years&{forgedQuery}";
        var outcomesEndpoint = $"{DashboardEndpoint}/projects/{project.Id}/outcomes?{forgedQuery}";

        await AssertVisibleDashboardAsync();

        await AssertErrorAsync(client, $"{DashboardEndpoint}/projects/{privateProject.Id}/outcomes",
            HttpStatusCode.NotFound, "Project not found.");
        await AssertErrorAsync(client, $"{DashboardEndpoint}/projects/{Guid.NewGuid()}/outcomes",
            HttpStatusCode.NotFound, "Project not found.");

        // Use domain lifecycle operations without renewing the requester's authentication.
        await using (var db = CreateKanbanDbContext())
        {
            var currentProject = await db.Projects.Include(item => item.Members).SingleAsync(item => item.Id == project.Id);
            switch (change)
            {
                case "membership":
                    currentProject.RemoveMember(requester.UserId);
                    break;
                case "project":
                    currentProject.Deactivate();
                    break;
                case "board":
                    (await db.Boards.SingleAsync(item => item.Id == board.Id)).Deactivate();
                    break;
                case "task":
                    (await db.TaskItems.SingleAsync(item => item.Id == task.Id)).SetActiveState(false);
                    break;
            }
            await db.SaveChangesAsync();
        }

        var membershipRemoved = change == "membership";
        var projectInactive = change == "project";
        (await GetJsonAsync<DashboardStatisticsDto>(client, statisticsEndpoint)).Should()
            .Be(new DashboardStatisticsDto(membershipRemoved ? 0 : 1, isOwner ? 1 : 0, 0, 0));
        (await GetJsonAsync<DashboardTaskDto[]>(client, tasksEndpoint)).Should().BeEmpty();
        (await GetJsonAsync<DashboardTaskCompletionHistoryDto>(client, historyEndpoint)).Periods.Sum(period => period.Count).Should().Be(0);

        var projects = await GetJsonAsync<JsonElement[]>(client, projectsEndpoint);
        if (membershipRemoved)
        {
            projects.Should().BeEmpty();
        }
        else
        {
            var preview = projects.Should().ContainSingle().Which;
            preview.GetProperty("projectId").GetGuid().Should().Be(project.Id);
            if (projectInactive)
            {
                preview.GetProperty("isActive").GetBoolean().Should().BeFalse();
                preview.EnumerateObject().Select(property => property.Name).Should()
                    .BeEquivalentTo("projectId", "name", "isActive", "owner");
            }
        }

        var lookup = await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, lookupEndpoint);
        lookup.TotalCount.Should().Be(membershipRemoved || projectInactive ? 0 : 1);
        lookup.Items.Count.Should().Be(membershipRemoved || projectInactive ? 0 : 1);
        if (membershipRemoved || projectInactive)
        {
            await AssertErrorAsync(client, outcomesEndpoint,
                membershipRemoved ? HttpStatusCode.NotFound : HttpStatusCode.Conflict,
                membershipRemoved ? "Project not found." : "Project is inactive.");
        }
        else
        {
            (await GetJsonAsync<DashboardProjectOutcomesDto>(client, outcomesEndpoint)).Should()
                .Be(new DashboardProjectOutcomesDto(0, 0, 0, 0));
        }

        // Restoring lifecycle state must restore visibility on the same authenticated session.
        await using (var db = CreateKanbanDbContext())
        {
            var currentProject = await db.Projects.Include(item => item.Members).SingleAsync(item => item.Id == project.Id);
            switch (change)
            {
                case "membership":
                    currentProject.RejoinMember(requester.UserId);
                    break;
                case "project":
                    currentProject.Activate();
                    break;
                case "board":
                    (await db.Boards.SingleAsync(item => item.Id == board.Id)).Activate();
                    break;
                case "task":
                    (await db.TaskItems.SingleAsync(item => item.Id == task.Id)).SetActiveState(true);
                    break;
            }
            await db.SaveChangesAsync();
        }

        await AssertVisibleDashboardAsync();

        async Task AssertVisibleDashboardAsync()
        {
            (await GetJsonAsync<DashboardStatisticsDto>(client, statisticsEndpoint)).Should()
                .Be(new DashboardStatisticsDto(1, isOwner ? 1 : 0, 1, 1));
            var preview = (await GetJsonAsync<DashboardProjectDto[]>(client, projectsEndpoint)).Should().ContainSingle().Which;
            preview.ProjectId.Should().Be(project.Id);
            preview.IsActive.Should().BeTrue();
            preview.ActiveBoardCount.Should().Be(1);
            preview.ActiveMemberCount.Should().Be(isOwner ? 1 : 2);
            (await GetJsonAsync<PagedResponse<DashboardProjectLookupDto>>(client, lookupEndpoint)).Items.Should().ContainSingle()
                .Which.ProjectId.Should().Be(project.Id);
            (await GetJsonAsync<DashboardTaskDto[]>(client, tasksEndpoint)).Should().ContainSingle().Which.TaskId.Should().Be(task.Id);
            (await GetJsonAsync<DashboardTaskCompletionHistoryDto>(client, historyEndpoint)).Periods.Sum(period => period.Count).Should().Be(1);
            (await GetJsonAsync<DashboardProjectOutcomesDto>(client, outcomesEndpoint)).Should()
                .Be(new DashboardProjectOutcomesDto(0, 1, 0, 0));
        }
    }

    private static async Task AssertErrorAsync(HttpClient client, string endpoint, HttpStatusCode status, string message)
    {
        using var response = await client.GetAsync(endpoint);
        response.StatusCode.Should().Be(status);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.EnumerateObject().Select(property => property.Name).Should().Equal("error");
        body.GetProperty("error").GetString().Should().Be(message);
    }
}
