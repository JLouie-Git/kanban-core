using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Features.Tasks.Create;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.Create;
using KanbanCore.Application.Features.TaskComments.Update;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

public sealed class TaskCommentsEndpointsTests(PostgresContainerFixture postgres) : ApiEndpointTestBase(postgres)
{
    [Fact]
    public async Task MembersCanComment_ButOnlyAuthorsCanEditAndDelete_EvenForOwnersAndAdmins()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        using var member = CreateClient(factory);
        using var admin = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        Authenticate(admin, (await LoginAsync(admin, "Administrator", "Admin:12345!")).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        await using (var identity = CreateAppDbContext())
        {
            var adminId = await identity.Users.Where(u => u.UserName == "Administrator").Select(u => u.Id).SingleAsync();
            await AddMemberAsync(owner, workspace.ProjectId, adminId);
        }
        var comment = await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest(" Member comment "));
        comment.AuthorUserId.Should().Be(memberUser.UserId);
        comment.Content.Should().Be("Member comment");
        comment.Version.Should().BeGreaterThan(0);
        var storedComment = (await GetJsonAsync<List<TaskCommentResponse>>(owner, workspace.Endpoint)).Single();
        storedComment.Id.Should().Be(comment.Id);
        foreach (var other in new[] { owner, admin })
        {
            (await other.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Override", comment.Version)))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Updated", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var updated = (await GetJsonAsync<List<TaskCommentResponse>>(member, workspace.Endpoint)).Single();
        updated.Content.Should().Be("Updated");
        updated.Version.Should().NotBe(comment.Version);
        updated.CreatedAt.Should().Be(storedComment.CreatedAt);
        updated.UpdatedAt.Should().BeOnOrAfter(comment.UpdatedAt);
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Stale", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await member.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await member.DeleteAsync($"{workspace.Endpoint}/{comment.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await member.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={updated.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetJsonAsync<List<TaskCommentResponse>>(member, workspace.Endpoint)).Should().BeEmpty();
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Owner root"));
        var reply = await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest("Member reply", root.Id));
        (await member.PutAsJsonAsync($"{workspace.Endpoint}/{root.Id}", new UpdateTaskCommentRequest("Override", root.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetJsonAsync<List<TaskCommentResponse>>(owner, workspace.Endpoint)).Should().Contain(c => c.Id == reply.Id);
    }

    [Fact]
    public async Task CommentsRequireCurrentMembership_IncludingForTheirAuthor()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        using var member = CreateClient(factory);
        using var outsider = CreateClient(factory);
        using var anonymous = CreateClient(factory);
        using var admin = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        Authenticate(outsider, (await RegisterAsync(outsider)).Token);
        Authenticate(admin, (await LoginAsync(admin, "Administrator", "Admin:12345!")).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        var comment = await PostJsonAsync<TaskCommentResponse>(member, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        (await owner.DeleteAsync($"/api/projects/{workspace.ProjectId}/members/{memberUser.UserId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var denied in new[] { member, outsider, admin, anonymous })
        {
            var expected = denied == anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound;
            (await denied.GetAsync(workspace.Endpoint)).StatusCode.Should().Be(expected);
            (await denied.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("New"))).StatusCode.Should().Be(expected);
            (await denied.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Changed", comment.Version)))
                .StatusCode.Should().Be(expected);
            (await denied.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
                .StatusCode.Should().Be(expected);
        }
        (await GetJsonAsync<List<TaskCommentResponse>>(owner, workspace.Endpoint)).Single().Content.Should().Be("Original");
    }

    [Fact]
    public async Task RepliesResolveToRoot_AndCrossTaskOrProjectRelationshipsAreRejected()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var otherProject = await CreateWorkspaceAsync(owner);
        var root = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Root"));
        var reply = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Reply", root.Id));
        var nested = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Nested", reply.Id));
        reply.ParentCommentId.Should().Be(root.Id);
        nested.ParentCommentId.Should().Be(root.Id);
        var secondTask = await PostJsonAsync<CreateTaskResponse>(owner, $"/api/boards/{workspace.BoardId}/tasks",
            new CreateTaskRequest(workspace.ColumnId, "Second task", null, null, 2, workspace.StatusId, DateTime.UtcNow.AddDays(1)));
        var sameProjectEndpoint = $"/api/boards/{workspace.BoardId}/tasks/{secondTask.Id}/comments";
        foreach (var endpoint in new[] { sameProjectEndpoint, otherProject.Endpoint })
        {
            (await owner.PostAsJsonAsync(endpoint, new CreateTaskCommentRequest("Invalid", root.Id)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.PutAsJsonAsync($"{endpoint}/{root.Id}", new UpdateTaskCommentRequest("Invalid", root.Version)))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await owner.DeleteAsync($"{endpoint}/{root.Id}?version={root.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        (await owner.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Missing", Guid.NewGuid())))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        foreach (var child in new[] { reply, nested })
            (await owner.DeleteAsync($"{workspace.Endpoint}/{child.Id}?version={child.Version}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{root.Id}?version={root.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("task")]
    [InlineData("board")]
    [InlineData("project")]
    public async Task InactiveParents_AllowOwnerReadsButRejectCommentWrites(string inactiveEntity)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var comment = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint, new CreateTaskCommentRequest("Original"));
        using var member = CreateClient(factory);
        var memberUser = await RegisterAsync(member);
        Authenticate(member, memberUser.Token);
        await AddMemberAsync(owner, workspace.ProjectId, memberUser.UserId);
        await using (var db = CreateKanbanDbContext())
        {
            if (inactiveEntity == "task")
                (await db.TaskItems.SingleAsync(t => t.Id == workspace.TaskId)).SetActiveState(false);
            else if (inactiveEntity == "board")
                (await db.Boards.SingleAsync(b => b.Id == workspace.BoardId)).Deactivate();
            else
                (await db.Projects.SingleAsync(p => p.Id == workspace.ProjectId)).Deactivate();
            await db.SaveChangesAsync();
        }
        (await owner.GetAsync(workspace.Endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.GetAsync(workspace.Endpoint)).StatusCode.Should().Be(
            inactiveEntity == "project" ? HttpStatusCode.Conflict : HttpStatusCode.OK);
        (await owner.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest("Blocked")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest("Blocked", comment.Version)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await owner.DeleteAsync($"{workspace.Endpoint}/{comment.Id}?version={comment.Version}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ContentMustBeNonBlankAndWithinLengthLimit()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var owner = CreateClient(factory);
        Authenticate(owner, (await RegisterAsync(owner)).Token);
        var workspace = await CreateWorkspaceAsync(owner);
        var comment = await PostJsonAsync<TaskCommentResponse>(owner, workspace.Endpoint,
            new CreateTaskCommentRequest(new string('a', 4000)));
        foreach (var content in new[] { null, "", " \r\n\t ", new string('a', 4001) })
        {
            (await owner.PostAsJsonAsync(workspace.Endpoint, new CreateTaskCommentRequest(content!)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await owner.PutAsJsonAsync($"{workspace.Endpoint}/{comment.Id}", new UpdateTaskCommentRequest(content!, comment.Version)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    private static async Task AddMemberAsync(HttpClient owner, Guid projectId, string userId)
        => (await owner.PostAsJsonAsync($"/api/projects/{projectId}/members", new AddProjectMemberRequest(userId)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

    private static async Task<Workspace> CreateWorkspaceAsync(HttpClient owner)
    {
        var project = await PostJsonAsync<CreateProjectResponse>(owner, "/api/projects", new CreateProjectRequest($"Project {Guid.NewGuid():N}", "Comment workflow tests"));
        var board = await PostJsonAsync<CreateBoardResponse>(owner, $"/api/projects/{project.Id}/boards", new CreateBoardRequest("Board", null, null, null));
        var column = await PostJsonAsync<CreateColumnResponse>(owner, $"/api/boards/{board.Id}/columns", new CreateColumnRequest("Backlog"));
        var status = await PostJsonAsync<CreateStatusResponse>(owner, $"/api/boards/{board.Id}/statuses", new CreateStatusRequest("Open"));
        var task = await PostJsonAsync<CreateTaskResponse>(owner, $"/api/boards/{board.Id}/tasks",
            new CreateTaskRequest(column.Id, "Task", null, null, 1, status.Id, DateTime.UtcNow.AddDays(1)));
        return new Workspace(project.Id, board.Id, column.Id, status.Id, task.Id);
    }

    private sealed record Workspace(Guid ProjectId, Guid BoardId, Guid ColumnId, Guid StatusId, Guid TaskId)
    {
        public string Endpoint => $"/api/boards/{BoardId}/tasks/{TaskId}/comments";
    }
}
