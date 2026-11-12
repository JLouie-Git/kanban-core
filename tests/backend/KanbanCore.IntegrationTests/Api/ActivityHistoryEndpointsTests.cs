using System.Net;
using System.Text.Json;
using FluentAssertions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

public sealed class ActivityHistoryEndpointsTests : ApiEndpointTestBase
{
    public ActivityHistoryEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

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
        var before = await GetJsonAsync<ActivityPageResponse>(client, endpoint);
        before.Items.Select(item => item.Id).Should().Equal(expected.Select(item => item.Id));
        before.Items[0].Actor.Should().Be(new ActivityUserResponse(owner.UserId, owner.Username, owner.Email));
        before.Items[1].Actor.Should().Be(new ActivityUserResponse("missing-actor", "Deleted User"));
        before.Items[2].Actor.Should().Be(new ActivityUserResponse(null, "System"));
        before.Items[0].OccurredAt.Should().Be(now);
        before.Items[0].FieldChanges.Should().BeEquivalentTo(expected[0].FieldChanges);
        await using var identity = CreateAppDbContext();
        (await identity.Users.SingleAsync(user => user.Id == owner.UserId)).SetDisplayName("Renamed owner");
        await identity.SaveChangesAsync();
        var after = await GetJsonAsync<ActivityPageResponse>(client, endpoint + "?pageSize=2");
        after.HasMore.Should().BeTrue();
        after.NextCursor.Should().NotBeNull();
        after.Items[0].Actor.Should().Be(new ActivityUserResponse(owner.UserId, "Renamed owner", owner.Email));
        after.Items[0].Task!.Name.Should().Be("Historical task");
        after.Items[0].FieldChanges.Should().BeEquivalentTo(expected[0].FieldChanges);
        var second = await GetJsonAsync<ActivityPageResponse>(client, endpoint + $"?pageSize=2&cursor={Uri.EscapeDataString(after.NextCursor!)}");
        second.Items.Select(item => item.Id).Should().Equal(expected.Skip(2).Select(item => item.Id));
        second.HasMore.Should().BeFalse();
        second.NextCursor.Should().BeNull();
        (await client.GetAsync(endpoint + "?pageSize=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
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
        (await GetJsonAsync<ActivityPageResponse>(client, endpoint)).Items.Should().BeEmpty();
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
    [Theory]
    [InlineData("project", "")]
    [InlineData("board", "")]
    [InlineData("task", "")]
    [InlineData("project", "actorUserId=reader")]
    [InlineData("board", "eventType=TaskUpdated")]
    [InlineData("task", "systemOnly=true")]
    [InlineData("project", "startAt=2026-11-01T00:00:00Z")]
    [InlineData("board", "endAt=2026-11-01T01:00:00Z")]
    [InlineData("task", "actorUserId=reader&eventType=TaskUpdated&startAt=2026-11-01T00:00:00Z&endAt=2026-11-01T01:00:00Z")]
    public async Task History_KeysetTraversalHandlesTiesInsertsAndBoundCursors(string scope, string filters)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Description", owner.UserId);
        var board = new Board(project.Id, "Board");
        var column = board.AddColumn("Tasks");
        var status = board.AddStatus("Open");
        var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow);
        db.AddRange(project, board, task);
        var p = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
        var b = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
        var t = new ActivityEntitySnapshot(task.Id.ToString(), task.Title);
        var timestamp = new DateTime(2026, 11, 1, 0, 30, 0, DateTimeKind.Utc).AddMicroseconds(123456);
        var actor = filters.Contains("systemOnly") ? null : "reader";
        for (var i = 1; i <= 7; i++) {
            db.Activities.Add(new(ActivityEventType.TaskUpdated, t, actor,
                i <= 5 ? timestamp : timestamp.AddMinutes(-1), p, b, t,
                id: Guid.Parse($"{i:x8}-0000-0000-0000-000000000000")));
        }
        // Nonmatching events must not consume space in filtered pages.
        if (filters.Length > 0)
            db.Activities.Add(new(ActivityEventType.TaskCommentDeleted, new(Guid.NewGuid().ToString()),
                "other-actor", filters.StartsWith("startAt=") ? timestamp.AddHours(-2) : timestamp.AddHours(2), p, b, t));
        await db.SaveChangesAsync();
        var endpoints = new[] {
            $"/api/projects/{project.Id}/activities",
            $"/api/projects/{project.Id}/boards/{board.Id}/activities",
            $"/api/boards/{board.Id}/tasks/{task.Id}/activities"
        };
        var endpoint = endpoints[scope == "project" ? 0 : scope == "board" ? 1 : 2];
        var query = $"?{filters}&pageSize=2";
        var expected = await db.Activities.Where(activity => activity.EventType == ActivityEventType.TaskUpdated)
            .OrderByDescending(activity => activity.OccurredAt).ThenByDescending(activity => activity.Id)
            .Select(activity => activity.Id).ToListAsync();
        var page = await GetJsonAsync<ActivityPageResponse>(client, endpoint + query);
        page.Items.Select(item => item.Id).Should().Equal(expected.Take(2));
        page.HasMore.Should().BeTrue();
        var firstCursor = page.NextCursor!;

        // Commit new events after the first response: one newer timestamp and one newer tied ID.
        db.Activities.AddRange(
            new Activity(ActivityEventType.TaskUpdated, t, actor, timestamp.AddMinutes(1), p, b, t),
            new Activity(ActivityEventType.TaskUpdated, t, actor, timestamp, p, b, t,
                id: Guid.Parse("ffffffff-0000-0000-0000-000000000000")));
        await db.SaveChangesAsync();
        var seen = page.Items.Select(item => item.Id).ToList();
        while (page.HasMore) {
            page.NextCursor.Should().NotBeNull();
            page = await GetJsonAsync<ActivityPageResponse>(client,
                endpoint + query + "&cursor=" + Uri.EscapeDataString(page.NextCursor!));
            seen.AddRange(page.Items.Select(item => item.Id));
            seen.Count.Should().BeLessThanOrEqualTo(expected.Count);
        }
        seen.Should().Equal(expected).And.OnlyHaveUniqueItems();
        page.Items.Should().ContainSingle();
        page.NextCursor.Should().BeNull();
        // Page size is not bound to the cursor; clients can change it between requests.
        var resized = await GetJsonAsync<ActivityPageResponse>(client,
            endpoint + $"?{filters}&pageSize=100&cursor={Uri.EscapeDataString(firstCursor)}");
        resized.Items.Select(item => item.Id).Should().Equal(expected.Skip(2));
        resized.HasMore.Should().BeFalse();
        resized.NextCursor.Should().BeNull();
        var changedFilters = filters.Length == 0 ? "eventType=TaskUpdated" : "";
        (await client.GetAsync(endpoint + $"?{changedFilters}&cursor={Uri.EscapeDataString(firstCursor)}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        foreach (var otherEndpoint in endpoints.Where(value => value != endpoint)) {
            (await client.GetAsync(otherEndpoint + query + "&cursor=" + Uri.EscapeDataString(firstCursor)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        var otherProject = new Project("Other project", "Description", owner.UserId);
        var otherBoard = new Board(otherProject.Id, "Other board");
        var otherColumn = otherBoard.AddColumn("Tasks");
        var otherStatus = otherBoard.AddStatus("Open");
        var otherTask = new TaskItem(otherBoard.Id, otherColumn.Id, otherStatus.Id, "Other task", 1, DateTime.UtcNow);
        db.AddRange(otherProject, otherBoard, otherTask);
        await db.SaveChangesAsync();
        var otherResourceEndpoint = scope switch {
            "project" => $"/api/projects/{otherProject.Id}/activities",
            "board" => $"/api/projects/{otherProject.Id}/boards/{otherBoard.Id}/activities",
            _ => $"/api/boards/{otherBoard.Id}/tasks/{otherTask.Id}/activities"
        };
        (await client.GetAsync(otherResourceEndpoint + query + "&cursor=" + Uri.EscapeDataString(firstCursor)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        foreach (var invalid in new[] { "", " ", "not-base64", "bnVsbA==", "e30=", firstCursor[..^4] }) {
            (await client.GetAsync(endpoint + query + "&cursor=" + Uri.EscapeDataString(invalid)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        using var json = JsonDocument.Parse(await client.GetStringAsync(endpoint + query));
        json.RootElement.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo("items", "hasMore", "nextCursor");
    }
}
