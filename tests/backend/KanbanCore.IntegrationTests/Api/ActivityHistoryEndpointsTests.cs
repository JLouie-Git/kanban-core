using System.Net;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

public sealed class ActivityHistoryEndpointsTests(PostgresContainerFixture postgres) : ApiEndpointTestBase(postgres)
{
    [Theory]
    [InlineData("project")]
    [InlineData("board")]
    [InlineData("task")]
    public async Task History_ScopesPagesResolvesActorsAndPreservesRecordedValues(string scope)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        var outsider = await RegisterAsync(client);
        await using var db = CreateKanbanDbContext();
        var project = new Project("Historical project", "Description", owner.UserId);
        project.AddMember(member.UserId);
        var board = new Board(project.Id, "Historical board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Historical task", 1, DateTime.UtcNow);
        var otherBoard = new Board(project.Id, "Other board");
        var otherTask = new TaskItem(board.Id, column.Id, status.Id, "Other task", 2, DateTime.UtcNow);
        db.AddRange(project, board, task, otherBoard, otherTask);
        var p = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
        var b = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
        var t = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);
        var now = new DateTime(2026, 10, 31, 1, 0, 0, DateTimeKind.Utc);
        Activity[] expected = [
            new(ActivityEventType.TaskUpdated, t, owner.UserId, now, p, b, t,
                [new("Title", "Original title", "Historical task", "Original label", "Historical label")]),
            new(ActivityEventType.TaskUpdated, t, "missing-actor", now.AddMinutes(-1), p, b, t),
            new(ActivityEventType.TaskUpdated, t, null, now.AddMinutes(-2), p, b, t),
            new(ActivityEventType.TaskCommentDeleted, new(Guid.NewGuid().ToString()), owner.UserId, now.AddMinutes(-3), p, b, t)
        ];
        db.Activities.AddRange(expected);
        if (scope != "project")
            db.Activities.Add(new(ActivityEventType.BoardCreated, new(otherBoard.Id.ToString(), otherBoard.Name), null, now.AddMinutes(1),
                p, new(otherBoard.Id.ToString(), otherBoard.Name)));
        if (scope == "task")
            db.Activities.Add(new(ActivityEventType.TaskCreated, new(otherTask.Id.ToString(), otherTask.Title), null, now.AddMinutes(2),
                p, b, new(otherTask.Id.ToString(), otherTask.Title)));
        var unrelatedProject = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Unrelated project");
        db.Activities.Add(new(ActivityEventType.ProjectCreated, unrelatedProject, null, now.AddMinutes(3), unrelatedProject));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var stored = await db.Activities.AsNoTracking().ToListAsync();
        var endpoint = scope switch {
            "project" => $"/api/projects/{project.Id}/activities",
            "board" => $"/api/projects/{project.Id}/boards/{board.Id}/activities",
            _ => $"/api/boards/{board.Id}/tasks/{task.Id}/activities"
        };
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Authenticate(client, outsider.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, member.Token);
        var before = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint);
        before.Items.Select(item => item.Id).Should().Equal(expected.Select(item => item.Id));
        before.Items[0].Actor.Should().Be(new ActivityUserResponse(owner.UserId, "No Display Name", owner.Email));
        before.Items[1].Actor.Should().Be(new ActivityUserResponse("missing-actor", "Deleted User"));
        before.Items[2].Actor.Should().Be(new ActivityUserResponse(null, "System"));
        before.Items[0].OccurredAt.Should().Be(now);
        before.Items[0].FieldChanges.Should().BeEquivalentTo(expected[0].FieldChanges);
        await using var identity = CreateAppDbContext();
        (await identity.Users.SingleAsync(user => user.Id == owner.UserId)).SetDisplayName("Renamed owner");
        await identity.SaveChangesAsync();
        var after = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?pageSize=2");
        after.TotalCount.Should().Be(4);
        after.TotalPages.Should().Be(2);
        after.Items[0].Actor.Should().Be(new ActivityUserResponse(owner.UserId, "Renamed owner", owner.Email));
        after.Items[0].Task!.Name.Should().Be("Historical task");
        after.Items[0].FieldChanges.Should().BeEquivalentTo(expected[0].FieldChanges);
        var second = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?page=2&pageSize=2");
        second.Items.Select(item => item.Id).Should().Equal(expected.Skip(2).Select(item => item.Id));
        (await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?page=3&pageSize=2")).Items.Should().BeEmpty();
        (await client.GetAsync(endpoint + "?page=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync(endpoint + "?pageSize=101")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var json = JsonDocument.Parse(await client.GetStringAsync(endpoint));
        var item = json.RootElement.GetProperty("items")[0];
        item.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "id", "eventType", "action", "isSignificantTaskActivity", "entityType", "entity", "occurredAt",
            "project", "board", "task", "parentCommentId", "fieldChanges", "actor", "affectedMember", "previousOwner", "newOwner");
        (await db.Activities.AsNoTracking().ToListAsync()).Should().BeEquivalentTo(stored);
        var currentProject = await db.Projects.Include(item => item.Members).SingleAsync(item => item.Id == project.Id);
        currentProject.RemoveMember(member.UserId);
        await db.SaveChangesAsync();
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, owner.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChildHistory_RequiresMatchingLiveParentsAndSupportsEmptyHistory(bool taskScope)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Description", owner.UserId);
        project.AddMember(member.UserId);
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
        var otherProject = new Project("Other", "Description", owner.UserId);
        var otherBoard = new Board(project.Id, "Other");
        db.AddRange(project, board, task, otherProject, otherBoard);
        await db.SaveChangesAsync();
        var endpoint = taskScope ? $"/api/boards/{board.Id}/tasks/{task.Id}/activities"
            : $"/api/projects/{project.Id}/boards/{board.Id}/activities";
        (await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint)).TotalCount.Should().Be(0);
        var mismatched = taskScope ? $"/api/boards/{otherBoard.Id}/tasks/{task.Id}/activities"
            : $"/api/projects/{otherProject.Id}/boards/{board.Id}/activities";
        (await client.GetAsync(mismatched)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var missing = taskScope ? $"/api/boards/{board.Id}/tasks/{Guid.NewGuid()}/activities"
            : $"/api/projects/{project.Id}/boards/{Guid.NewGuid()}/activities";
        (await client.GetAsync(missing)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, member.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
        project.Deactivate();
        await db.SaveChangesAsync();
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, owner.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
