using System.Net;
using FluentAssertions;
using KanbanCore.Application.Features.AccountActivities.GetList;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

public sealed class AccountActivityEndpointsTests : ApiEndpointTestBase
{
    public AccountActivityEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task History_ReturnsOnlyApprovedValueChangesWithoutLabels()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        await using var identity = CreateAppDbContext();
        var activity = new AccountActivity(ActivityEventType.UserAccountProfileUpdated, owner.UserId, null, DateTime.UtcNow);
        identity.AccountActivities.Add(activity);
        await identity.SaveChangesAsync();
        // Insert metadata directly to exercise the read filter independently of the recorder.
        const string metadata = """
            [{"FieldName":"PasswordHash","OldValue":"private-secret","NewValue":null},
             {"FieldName":"Email","OldValue":"old-private@example.test","NewValue":"new-private@example.test"},
             {"FieldName":"UserName","OldValue":"same-user","NewValue":"same-user","OldValueLabel":"Before label","NewValueLabel":"After label"},
             {"FieldName":"DisplayName","OldValue":"Before","NewValue":"After","OldValueLabel":"private-label"}]
            """;
        await identity.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"AccountActivities\" SET \"FieldChanges\" = CAST({metadata} AS jsonb) WHERE \"Id\" = {activity.Id}");
        Authenticate(client, owner.Token);

        var page = await GetJsonAsync<AccountActivityPageResponse>(client, "/api/me/activities");

        var change = page.Items.Should().ContainSingle().Which.FieldChanges.Should().ContainSingle().Which;
        change.FieldName.Should().Be("DisplayName");
        change.OldValue.Should().Be("Before");
        change.NewValue.Should().Be("After");
        change.OldValueLabel.Should().BeNull();
        change.NewValueLabel.Should().BeNull();
        var body = await client.GetStringAsync("/api/me/activities");
        body.Should().NotContain("private-secret").And.NotContain("private-label").And.NotContain("PasswordHash");
        body.Should().NotContain("old-private@example.test").And.NotContain("new-private@example.test");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task History_ResolvesActorNameFallbacks(bool hasUsername, bool hasEmail)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var actor = await RegisterAsync(client);
        await using var identity = CreateAppDbContext();
        var profile = await identity.Users.SingleAsync(user => user.Id == actor.UserId);
        if (!hasUsername)
            profile.UserName = null;
        if (!hasEmail)
            profile.Email = null;
        identity.AccountActivities.Add(new(ActivityEventType.UserAccountPasswordChanged, owner.UserId, actor.UserId, DateTime.UtcNow));
        await identity.SaveChangesAsync();
        Authenticate(client, owner.Token);

        var page = await GetJsonAsync<AccountActivityPageResponse>(client, "/api/me/activities");

        var expectedName = "No Display Name";
        if (hasUsername)
            expectedName = actor.Username;
        else if (hasEmail)
            expectedName = actor.Email;
        var resolvedActor = page.Items.Should().ContainSingle().Which.Actor;
        resolvedActor.DisplayName.Should().Be(expectedName);
        resolvedActor.Email.Should().Be(hasEmail ? actor.Email : null);

        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);
        var adminPage = await GetJsonAsync<AccountActivityPageResponse>(client, $"/api/admin/users/{owner.UserId}/activities");
        adminPage.Items.Should().ContainSingle().Which.Actor.Email.Should().Be(hasEmail ? actor.Email : null);
    }

    [Fact]
    public async Task History_RequiresAuthenticationAndSystemAdministrationBeforeTargetLookup()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var projectAdmin = await RegisterAsync(client);
        var target = await RegisterAsync(client);
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Description", owner.UserId);
        project.AddMember(projectAdmin.UserId);
        project.ChangeMemberRole(projectAdmin.UserId, "Admin");
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        (await client.GetAsync("/api/me/activities")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync($"/api/admin/users/{target.UserId}/activities")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach (var caller in new[] { owner, projectAdmin, target }) {
            Authenticate(client, caller.Token);
            foreach (var id in new[] { target.UserId, "nonexistent-account" }) {
                var response = await client.GetAsync($"/api/admin/users/{id}/activities");
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
                (await response.Content.ReadAsStringAsync()).Should().NotContain(target.Email);
            }
        }

        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);
        (await client.GetAsync("/api/admin/users/nonexistent-account/activities")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using var identity = CreateAppDbContext();
        var administrator = await identity.Users.SingleAsync(user => user.UserName == "Administrator");
        administrator.Deactivate();
        await identity.SaveChangesAsync();
        (await client.GetAsync($"/api/admin/users/{target.UserId}/activities")).StatusCode.Should().BeOneOf(
            HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task History_IsolatesAccountAndProjectScopesAndResolvesActorsWithoutChangingSnapshots()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        await using var identity = CreateAppDbContext();
        var profile = await identity.Users.SingleAsync(user => user.Id == owner.UserId);
        profile.SetDisplayName("Current name");
        var now = DateTime.UtcNow;
        AccountActivity[] history = [
            new(ActivityEventType.UserAccountProfileUpdated, owner.UserId, owner.UserId, now,
                [new("DisplayName", "Original name", "Historical name")]),
            new(ActivityEventType.UserAccountPasswordChanged, owner.UserId, null, now.AddMinutes(-1)),
            new(ActivityEventType.UserAccountEmailVerified, owner.UserId, "deleted-actor", now.AddMinutes(-2))
        ];
        identity.AccountActivities.AddRange(history);
        identity.AccountActivities.Add(new(ActivityEventType.UserAccountPasswordChanged, other.UserId, owner.UserId, now));
        await identity.SaveChangesAsync();
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Description", owner.UserId);
        db.Projects.Add(project);
        var projectActivity = new Activity(ActivityEventType.ProjectCreated, new(project.Id.ToString(), project.Name),
            owner.UserId, now, new(project.Id.ToString(), project.Name));
        db.Activities.Add(projectActivity);
        await db.SaveChangesAsync();

        Authenticate(client, owner.Token);
        var page = await GetJsonAsync<AccountActivityPageResponse>(client, $"/api/me/activities?userId={other.UserId}");
        page.Items.Select(item => item.Id).Should().Equal(history.Select(item => item.Id));
        page.Items.Should().OnlyContain(item => item.UserId == owner.UserId);
        page.Items[0].Actor.DisplayName.Should().Be("Current name");
        page.Items[0].Actor.Email.Should().Be(owner.Email);
        page.Items[0].FieldChanges.Should().BeEquivalentTo(history[0].FieldChanges);
        page.Items[1].Actor.DisplayName.Should().Be("System");
        page.Items[1].Actor.Email.Should().BeNull();
        page.Items[1].FieldChanges.Should().BeEmpty();
        page.Items[2].Actor.DisplayName.Should().Be("Deleted User");
        page.Items[2].Actor.Email.Should().BeNull();
        page.HasMore.Should().BeFalse();
        page.NextCursor.Should().BeNull();
        var projects = await GetJsonAsync<ActivityPageResponse>(client, $"/api/projects/{project.Id}/activities");
        projects.Items.Should().ContainSingle().Which.Id.Should().Be(projectActivity.Id);

        Authenticate(client, other.Token);
        var otherPage = await GetJsonAsync<AccountActivityPageResponse>(client, "/api/me/activities");
        otherPage.Items.Should().ContainSingle().Which.UserId.Should().Be(other.UserId);
    }

    [Fact]
    public async Task History_AdminCanReadDeactivatedAccountsAndCurrentInactiveActorNames()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var target = await RegisterAsync(client);
        await using var identity = CreateAppDbContext();
        var profile = await identity.Users.SingleAsync(user => user.Id == target.UserId);
        profile.SetDisplayName("Inactive actor");
        profile.Deactivate();
        var activity = new AccountActivity(ActivityEventType.UserAccountDeactivated, target.UserId, target.UserId, DateTime.UtcNow);
        identity.AccountActivities.Add(activity);
        await identity.SaveChangesAsync();
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);
        var page = await GetJsonAsync<AccountActivityPageResponse>(client, $"/api/admin/users/{target.UserId}/activities");
        page.Items.Should().ContainSingle().Which.Actor.DisplayName.Should().Be("Inactive actor");
        page.Items[0].Id.Should().Be(activity.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task History_FiltersBeforePaginationAndBindsCursorsToAccountScopeAndFilters(bool asAdmin)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var other = await RegisterAsync(client);
        await using var identity = CreateAppDbContext();
        var now = new DateTime(2026, 11, 1, 1, 0, 0, DateTimeKind.Utc);
        AccountActivity[] history = [
            new(ActivityEventType.UserAccountProfileUpdated, owner.UserId, owner.UserId, now),
            new(ActivityEventType.UserAccountProfileUpdated, owner.UserId, owner.UserId, now),
            new(ActivityEventType.UserAccountPasswordChanged, owner.UserId, null, now.AddMinutes(-30)),
            new(ActivityEventType.UserAccountProfileUpdated, owner.UserId, "deleted", now.AddMinutes(-60))
        ];
        identity.AccountActivities.AddRange(history);
        identity.AccountActivities.Add(new(ActivityEventType.UserAccountProfileUpdated, other.UserId, owner.UserId, now));
        await identity.SaveChangesAsync();
        var endpoint = "/api/me/activities";
        if (asAdmin) {
            var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
            Authenticate(client, admin.Token);
            endpoint = $"/api/admin/users/{owner.UserId}/activities";
        } else {
            Authenticate(client, owner.Token);
        }

        var filter = $"actorUserId={owner.UserId}&eventType=UserAccountProfileUpdated";
        var first = await GetJsonAsync<AccountActivityPageResponse>(client, endpoint + $"?{filter}&pageSize=1");
        first.Items.Should().ContainSingle();
        first.HasMore.Should().BeTrue();
        var cursor = Uri.EscapeDataString(first.NextCursor!);
        // A later insert must not shift the continuation, including tied timestamps.
        identity.AccountActivities.Add(new(ActivityEventType.UserAccountProfileUpdated, owner.UserId, owner.UserId, now.AddMinutes(1)));
        await identity.SaveChangesAsync();
        var second = await GetJsonAsync<AccountActivityPageResponse>(client, endpoint + $"?{filter}&pageSize=1&cursor={cursor}");
        second.Items.Should().ContainSingle();
        first.Items.Concat(second.Items).Select(item => item.Id).Should().BeEquivalentTo(history.Take(2).Select(item => item.Id));
        second.HasMore.Should().BeFalse();
        second.NextCursor.Should().BeNull();
        (await client.GetAsync(endpoint + $"?cursor={cursor}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var start = "2026-11-01T00:30:00Z";
        var end = "2026-11-01T01:00:00Z";
        var range = await GetJsonAsync<AccountActivityPageResponse>(client, endpoint + $"?startAt={start}&endAt={end}");
        range.Items.Should().ContainSingle().Which.Id.Should().Be(history[2].Id);
        var system = await GetJsonAsync<AccountActivityPageResponse>(client, endpoint + $"?systemOnly=true&startAt={start}&endAt={end}");
        system.Items.Should().ContainSingle().Which.Id.Should().Be(history[2].Id);
        var until = await GetJsonAsync<AccountActivityPageResponse>(client, endpoint + $"?endAt={start}");
        until.Items.Should().ContainSingle().Which.Id.Should().Be(history[3].Id);
        var empty = await GetJsonAsync<AccountActivityPageResponse>(client, endpoint + "?eventType=ProjectCreated");
        empty.Items.Should().BeEmpty();
        empty.HasMore.Should().BeFalse();
        empty.NextCursor.Should().BeNull();
        foreach (var invalid in new[] {
            "pageSize=0", "pageSize=101", "cursor=invalid", "cursor=", "eventType=99999", "eventType=unknown",
            "startAt=invalid", "startAt=2026-11-01T00:31:00Z", "endAt=2026-11-01T01:00:01Z",
            "startAt=2026-11-01T00:30:00%2B01:00", $"startAt={end}&endAt={start}",
            $"startAt={start}&endAt={start}", "actorUserId=", "systemOnly=true&actorUserId=actor"
        }) {
            (await client.GetAsync(endpoint + "?" + invalid)).StatusCode.Should().Be(HttpStatusCode.BadRequest, invalid);
        }

        if (asAdmin) {
            endpoint = $"/api/admin/users/{other.UserId}/activities";
        } else {
            Authenticate(client, other.Token);
        }
        (await client.GetAsync(endpoint + $"?{filter}&cursor={cursor}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var projectCursor = new ActivityCursor(ActivityCursor.ProjectScope, null, Guid.NewGuid(), new(), now, Guid.NewGuid()).Encode();
        (await client.GetAsync(endpoint + "?cursor=" + Uri.EscapeDataString(projectCursor))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
