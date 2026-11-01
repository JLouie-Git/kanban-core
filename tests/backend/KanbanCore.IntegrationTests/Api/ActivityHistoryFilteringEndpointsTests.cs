using System.Net;
using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

public sealed class ActivityHistoryFilteringEndpointsTests(PostgresContainerFixture postgres) : ApiEndpointTestBase(postgres)
{
    [Theory]
    [InlineData("project")]
    [InlineData("board")]
    [InlineData("task")]
    public async Task History_ValidatesHalfHourIntervalsAndPreservesDateBoundaries(string scope)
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
        var now = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var before = new Activity(ActivityEventType.TaskUpdated, t, null, now.AddMinutes(30).AddMicroseconds(-1), p, b, t);
        var atStart = new Activity(ActivityEventType.TaskUpdated, t, null, now.AddMinutes(30), p, b, t);
        var atEnd = new Activity(ActivityEventType.TaskUpdated, t, null, now.AddMinutes(60), p, b, t);
        db.Activities.AddRange(before, atStart, atEnd);
        await db.SaveChangesAsync();
        var endpoint = scope switch {
            "project" => $"/api/projects/{project.Id}/activities",
            "board" => $"/api/projects/{project.Id}/boards/{board.Id}/activities",
            _ => $"/api/boards/{board.Id}/tasks/{task.Id}/activities"
        };
        var start = Uri.EscapeDataString(atStart.OccurredAt.ToString("O"));
        var end = Uri.EscapeDataString(atEnd.OccurredAt.ToString("O"));
        var from = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?startAt={start}");
        from.Items.Select(item => item.Id).Should().Equal(atEnd.Id, atStart.Id);
        from.TotalCount.Should().Be(2);
        var until = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?endAt={start}");
        until.Items.Should().ContainSingle().Which.Id.Should().Be(before.Id);
        var range = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?startAt={start}&endAt={end}");
        range.Items.Should().ContainSingle().Which.Id.Should().Be(atStart.Id);

        foreach (var parameter in new[] { "startAt", "endAt" }) {
            foreach (var time in new[] {
                now.AddMinutes(1), now.AddMinutes(29), now.AddMinutes(31),
                now.AddSeconds(1), now.AddMilliseconds(1), now.AddTicks(1), atStart.OccurredAt.AddTicks(1)
            }) {
                var invalid = Uri.EscapeDataString(time.ToString("O"));
                var response = await client.GetAsync(endpoint + $"?{parameter}={invalid}");
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await response.Content.ReadAsStringAsync()).Should().Contain("30-minute interval");
            }
        }
    }

    [Theory]
    [InlineData("project")]
    [InlineData("board")]
    [InlineData("task")]
    public async Task History_FiltersWithinScopeBeforePaginationAndPreservesAuthorization(string scope)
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
            new(ActivityEventType.TaskUpdated, t, "missing-actor", now.AddMinutes(-30), p, b, t),
            new(ActivityEventType.TaskUpdated, t, null, now.AddMinutes(-60), p, b, t),
            new(ActivityEventType.TaskCommentDeleted, new(Guid.NewGuid().ToString()), owner.UserId, now.AddMinutes(-90), p, b, t)
        ];
        db.Activities.AddRange(expected);
        if (scope != "project")
            db.Activities.Add(new(ActivityEventType.TaskUpdated, t, owner.UserId, now,
                p, new(otherBoard.Id.ToString(), otherBoard.Name), t));
        if (scope == "task")
            db.Activities.Add(new(ActivityEventType.TaskUpdated, new(otherTask.Id.ToString(), otherTask.Title), owner.UserId, now,
                p, b, new(otherTask.Id.ToString(), otherTask.Title)));
        var unrelatedProject = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Unrelated project");
        db.Activities.Add(new(ActivityEventType.TaskUpdated, t, owner.UserId, now, unrelatedProject,
            new(Guid.NewGuid().ToString(), "Unrelated board"), t));
        await db.SaveChangesAsync();
        var endpoint = scope switch {
            "project" => $"/api/projects/{project.Id}/activities",
            "board" => $"/api/projects/{project.Id}/boards/{board.Id}/activities",
            _ => $"/api/boards/{board.Id}/tasks/{task.Id}/activities"
        };
        (await client.GetAsync(endpoint + "?eventType=TaskUpdated")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await using var identity = CreateAppDbContext();
        (await identity.Users.SingleAsync(user => user.Id == owner.UserId)).SetDisplayName("Renamed owner");
        await identity.SaveChangesAsync();
        Authenticate(client, member.Token);
        var actorFilter = $"actorUserId={owner.UserId}";
        var actorPage = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?" + actorFilter);
        actorPage.Items.Select(item => item.Id).Should().Equal(expected[0].Id, expected[3].Id);
        actorPage.TotalCount.Should().Be(2);
        var missingActor = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?actorUserId=missing-actor");
        missingActor.Items.Should().ContainSingle().Which.Id.Should().Be(expected[1].Id);
        var system = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?systemOnly=true");
        system.Items.Should().ContainSingle().Which.Id.Should().Be(expected[2].Id);
        var events = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?eventType=TaskUpdated");
        events.Items.Select(item => item.Id).Should().Equal(expected.Take(3).Select(item => item.Id));
        var start = Uri.EscapeDataString(now.AddMinutes(-60).ToString("O"));
        var end = Uri.EscapeDataString(now.AddMinutes(-30).ToString("O"));
        var from = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?startAt={start}");
        from.Items.Select(item => item.Id).Should().Equal(expected.Take(3).Select(item => item.Id));
        var until = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?endAt={end}");
        until.Items.Select(item => item.Id).Should().Equal(expected.Skip(2).Select(item => item.Id));
        var range = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?startAt={start}&endAt={end}");
        range.Items.Should().ContainSingle().Which.Id.Should().Be(expected[2].Id);
        var combined = $"{actorFilter}&eventType=TaskUpdated&startAt={start}&endAt={Uri.EscapeDataString(now.AddMinutes(30).ToString("O"))}";
        var match = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?" + combined);
        match.Items.Should().ContainSingle().Which.Id.Should().Be(expected[0].Id);
        var systemMatch = await GetJsonAsync<PagedResponse<ActivityResponse>>(client,
            endpoint + $"?systemOnly=true&eventType=TaskUpdated&startAt={start}&endAt={end}");
        systemMatch.Items.Should().ContainSingle().Which.Id.Should().Be(expected[2].Id);
        var filteredFirst = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?{actorFilter}&pageSize=1");
        filteredFirst.TotalCount.Should().Be(2);
        filteredFirst.TotalPages.Should().Be(2);
        filteredFirst.Items.Should().ContainSingle().Which.Id.Should().Be(expected[0].Id);
        var filteredSecond = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + $"?{actorFilter}&pageSize=1&page=2");
        filteredSecond.Items.Should().ContainSingle().Which.Id.Should().Be(expected[3].Id);
        var empty = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?actorUserId=no-matching-actor");
        empty.Items.Should().BeEmpty();
        empty.TotalCount.Should().Be(0);
        empty.TotalPages.Should().Be(0);
        var emptyCombination = await GetJsonAsync<PagedResponse<ActivityResponse>>(client,
            endpoint + $"?{actorFilter}&eventType=TaskUpdated&startAt={start}&endAt={end}");
        emptyCombination.Items.Should().BeEmpty();
        var displayName = await GetJsonAsync<PagedResponse<ActivityResponse>>(client, endpoint + "?actorUserId=Renamed%20owner");
        displayName.Items.Should().BeEmpty();
        Authenticate(client, outsider.Token);
        (await client.GetAsync(endpoint + "?" + combined)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync(endpoint + "?actorUserId=no-matching-actor")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, member.Token);
        foreach (var invalid in new[] {
            "actorUserId=", "actorUserId=%20", "eventType=Unknown", "eventType=99999",
            "startAt=invalid", "endAt=invalid", "systemOnly=invalid", $"systemOnly=true&{actorFilter}",
            $"startAt={end}&endAt={start}", $"startAt={start}&endAt={start}",
            "startAt=2026-10-31T01:00:00%2B01:00", "endAt=2026-10-31T01:00:00%2B01:00"
        }) {
            (await client.GetAsync(endpoint + "?" + invalid)).StatusCode.Should().Be(HttpStatusCode.BadRequest, invalid);
        }
    }
}
