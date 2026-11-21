using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Update;
using KanbanCore.Application.Features.Columns.Update;
using KanbanCore.Application.Features.Me.GetDashboardProjects;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Features.Tasks.Update;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class DashboardProjectsEndpointsTests : ApiEndpointTestBase
{
    private const string ProjectsEndpoint = "/api/me/dashboard/projects";

    public DashboardProjectsEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task GetProjects_ShouldRequireAuthenticationAndUseOnlyTheSessionAccount()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);

        using var anonymous = await client.GetAsync(ProjectsEndpoint);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        var project = new Project("Other project", "Private project", other.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync();
        }

        Authenticate(client, other.Token);
        var projects = await GetJsonAsync<DashboardProjectDto[]>(client, ProjectsEndpoint);
        projects.Should().ContainSingle().Which.ProjectId.Should().Be(project.Id);

        Authenticate(client, requester.Token);
        (await GetJsonAsync<DashboardProjectDto[]>(client, $"{ProjectsEndpoint}?userId={other.UserId}"))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task GetProjects_ShouldLimitAndOrderEligibleProjectsAndOmitInactiveProjectCounts()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var requester = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        Authenticate(client, requester.Token);

        var shared = new Project("Shared", "Project with active and inactive boards", other.UserId);
        shared.AddMember(requester.UserId);
        shared.AddMember("former-member");
        shared.RemoveMember("former-member");
        shared.Boards.Add(new Board(shared.Id, "Active board"));
        var inactiveBoard = new Board(shared.Id, "Inactive board");
        inactiveBoard.Deactivate();
        shared.Boards.Add(inactiveBoard);

        var inactive = new Project("Inactive", "Inactive owned project", requester.UserId);
        inactive.Boards.Add(new Board(inactive.Id, "Board under inactive project"));
        inactive.Deactivate();

        var removed = new Project("Removed", "Removed membership", other.UserId);
        removed.AddMember(requester.UserId);
        removed.RemoveMember(requester.UserId);
        var deactivated = new Project("Deactivated", "Membership deactivated with project", other.UserId);
        deactivated.AddMember(requester.UserId);
        deactivated.Deactivate();

        var tied = Enumerable.Range(1, 5)
            .Select(number => new Project($"Tied {number}", "Same update time", requester.UserId))
            .OrderByDescending(project => project.Id)
            .ToArray();

        var createdAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var updatedAt = createdAt.AddDays(1);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.AddRange(tied);
            db.Projects.AddRange(shared, inactive, removed, deactivated);
            foreach (var entry in db.ChangeTracker.Entries<Project>())
            {
                entry.Property(project => project.CreatedAt).CurrentValue = createdAt;
                entry.Property(project => project.UpdatedAt).CurrentValue = updatedAt;
            }

            db.Entry(shared).Property(project => project.UpdatedAt).CurrentValue = updatedAt.AddDays(1);
            db.Entry(inactive).Property(project => project.UpdatedAt).CurrentValue = updatedAt.AddDays(2);
            db.Entry(removed).Property(project => project.UpdatedAt).CurrentValue = updatedAt.AddDays(3);
            db.Entry(deactivated).Property(project => project.UpdatedAt).CurrentValue = updatedAt.AddDays(4);
            await db.SaveChangesAsync();
        }

        var json = await GetJsonAsync<JsonElement[]>(client, ProjectsEndpoint);
        var projects = json.Select(project => project.Deserialize<DashboardProjectDto>(JsonOptions)!).ToArray();
        projects.Select(project => project.ProjectId).Should().Equal(
            new[] { inactive.Id, shared.Id }.Concat(tied.Select(project => project.Id).Order().Take(3)));

        json[0].EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "projectId", "name", "isActive", "owner");
        json[1].EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "projectId", "name", "isActive", "owner", "activeBoardCount", "activeMemberCount");
        projects[0].Should().Be(new DashboardProjectDto(
            inactive.Id, inactive.Name, false,
            new ProjectOwnerResponse(requester.UserId, null, requester.Username, requester.Email),
            null, null));
        projects[1].Should().Be(new DashboardProjectDto(
            shared.Id, shared.Name, true,
            new ProjectOwnerResponse(other.UserId, null, other.Username, other.Email),
            1, 2));
        projects[2].ActiveBoardCount.Should().Be(0);
    }

    [Fact]
    public async Task GetProjects_ShouldReflectCurrentProjectMetadataOwnershipAndMembership()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var ownerClient = CreateClient(factory);
        using var memberClient = CreateClient(factory);
        var owner = await RegisterAsync(ownerClient);
        var member = await RegisterAsync(memberClient);
        Authenticate(ownerClient, owner.Token);
        Authenticate(memberClient, member.Token);

        var project = new Project("Shared", "Original description", owner.UserId);
        project.AddMember(member.UserId);
        var originalTimestamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            db.Entry(project).Property(item => item.CreatedAt).CurrentValue = originalTimestamp;
            db.Entry(project).Property(item => item.UpdatedAt).CurrentValue = originalTimestamp;
            await db.SaveChangesAsync();
        }

        var before = (await GetJsonAsync<DashboardProjectDto[]>(memberClient, ProjectsEndpoint)).Single();
        before.Owner.UserId.Should().Be(owner.UserId);

        var projectEndpoint = $"/api/projects/{project.Id}";
        using var update = await ownerClient.PutAsJsonAsync(projectEndpoint,
            new UpdateProjectRequest("Renamed project", "Updated description", null, null, project.Version));
        update.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var transfer = await ownerClient.PostAsJsonAsync($"{projectEndpoint}/transfer-owner",
            new TransferProjectOwnerRequest(member.UserId));
        transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using (var db = CreateAppDbContext())
        {
            var newOwner = await db.Users.SingleAsync(user => user.Id == member.UserId);
            newOwner.SetDisplayName("Current owner name");
            await db.SaveChangesAsync();
        }

        using var removal = await memberClient.DeleteAsync($"{projectEndpoint}/members/{owner.UserId}");
        removal.StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await GetJsonAsync<DashboardProjectDto[]>(ownerClient, ProjectsEndpoint)).Should().BeEmpty();
        var current = (await GetJsonAsync<DashboardProjectDto[]>(memberClient, ProjectsEndpoint)).Single();
        current.Name.Should().Be("Renamed project");
        current.Owner.Should().Be(new ProjectOwnerResponse(member.UserId, "Current owner name", member.Username, member.Email));
        current.ActiveMemberCount.Should().Be(1);

        await using var currentDb = CreateKanbanDbContext();
        var persisted = await currentDb.Projects.SingleAsync(item => item.Id == project.Id);
        persisted.Description.Should().Be("Updated description");
        persisted.CreatedAt.Should().Be(originalTimestamp);
        persisted.UpdatedAt.Should().BeAfter(originalTimestamp);
    }

    [Fact]
    public async Task GetProjects_ShouldKeepProjectUpdateTimeWhenItsBoardColumnStatusAndTaskChange()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);

        var project = new Project("Project", "Project with a board", owner.UserId);
        var board = new Board(project.Id, "Board");
        project.Boards.Add(board);
        var column = board.AddColumn("Work");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.Date.AddDays(1));
        board.TaskItems.Add(task);
        await using (var db = CreateKanbanDbContext())
        {
            db.Projects.Add(project);
            await db.SaveChangesAsync();
        }

        var initial = (await GetJsonAsync<DashboardProjectDto[]>(client, ProjectsEndpoint)).Single();
        DateTime initialUpdatedAt;
        await using (var db = CreateKanbanDbContext())
        {
            initialUpdatedAt = await db.Projects.Where(item => item.Id == project.Id)
                .Select(item => item.UpdatedAt).SingleAsync();
        }
        using var boardUpdate = await client.PatchAsJsonAsync($"/api/projects/{project.Id}/boards/{board.Id}",
            new UpdateBoardRequest("Updated board", null, null, null, board.Version));
        boardUpdate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var columnUpdate = await client.PutAsJsonAsync($"/api/boards/{board.Id}/columns/{column.Id}",
            new UpdateColumnRequest("Updated column", column.Version));
        columnUpdate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var statusUpdate = await client.PutAsJsonAsync($"/api/boards/{board.Id}/statuses/{status.Id}",
            new UpdateStatusRequest("Updated status", status.Version));
        statusUpdate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var taskUpdate = await client.PutAsJsonAsync($"/api/boards/{board.Id}/tasks/{task.Id}",
            new UpdateTaskRequest("Updated task", null, null, status.Id, task.DueDate, task.Version));
        taskUpdate.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var current = (await GetJsonAsync<DashboardProjectDto[]>(client, ProjectsEndpoint)).Single();
        current.ProjectId.Should().Be(initial.ProjectId);
        await using var currentDb = CreateKanbanDbContext();
        var currentUpdatedAt = await currentDb.Projects.Where(item => item.Id == project.Id)
            .Select(item => item.UpdatedAt).SingleAsync();
        currentUpdatedAt.Should().Be(initialUpdatedAt);
    }
}
