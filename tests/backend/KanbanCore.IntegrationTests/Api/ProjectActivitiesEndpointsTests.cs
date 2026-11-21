using System.Net;
using FluentAssertions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.IntegrationTests.Api;

public sealed class ProjectActivitiesEndpointsTests : ApiEndpointTestBase
{
    public ProjectActivitiesEndpointsTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task History_ResolvesCurrentNamesAfterRenameAndLeaving_AndPreservesHistoricalValues()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        Authenticate(client, owner.Token);
        await using var db = CreateKanbanDbContext();
        var project = new Project("Historical Project", "Description", owner.UserId);
        project.AddMember(member.UserId);
        db.Projects.Add(project);
        var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
        var transfer = new Activity(ActivityEventType.ProjectOwnershipTransferred, snapshot, owner.UserId, DateTime.UtcNow,
            project: snapshot, fieldChanges: [new(ActivityFieldNames.Project.OwnerUserId, owner.UserId, member.UserId)]);
        db.Activities.AddRange(transfer,
            new Activity(ActivityEventType.MembershipRemoved, new(member.UserId), owner.UserId, DateTime.UtcNow,
                project: snapshot));
        await db.SaveChangesAsync();
        var endpoint = $"/api/projects/{project.Id}/activities";
        var before = await GetJsonAsync<ActivityPageResponse>(client, endpoint);
        before.Items.Should().OnlyContain(item => item.Actor.DisplayName == owner.Username && item.Actor.Email == owner.Email);
        before.Items.Single(item => item.EntityType == ActivityEntityType.ProjectMember)
            .AffectedMember.Should().Be(new ActivityUserResponse(member.UserId, member.Username, member.Email));
        var initialOwnership = before.Items.Single(item => item.Id == transfer.Id);
        initialOwnership.PreviousOwner.Should().Be(new ActivityUserResponse(owner.UserId, owner.Username, owner.Email));
        initialOwnership.NewOwner.Should().Be(new ActivityUserResponse(member.UserId, member.Username, member.Email));
        var firstPage = await GetJsonAsync<ActivityPageResponse>(client, endpoint + "?pageSize=1");
        var secondPage = await GetJsonAsync<ActivityPageResponse>(client, endpoint + $"?pageSize=1&cursor={Uri.EscapeDataString(firstPage.NextCursor!)}");
        firstPage.HasMore.Should().BeTrue();
        firstPage.NextCursor.Should().NotBeNull();
        firstPage.Items.Single().Id.Should().Be(before.Items[0].Id);
        secondPage.Items.Single().Id.Should().Be(before.Items[1].Id);

        await using var identity = CreateAppDbContext();
        (await identity.Users.SingleAsync(user => user.Id == owner.UserId)).SetDisplayName("Current Owner");
        (await identity.Users.SingleAsync(user => user.Id == member.UserId)).SetDisplayName("Current Member");
        await identity.SaveChangesAsync();
        project.RemoveMember(member.UserId);
        await db.SaveChangesAsync();
        var after = await GetJsonAsync<ActivityPageResponse>(client, endpoint);
        after.Items.Should().OnlyContain(item => item.Actor!.DisplayName == "Current Owner");
        after.Items.Single(item => item.EntityType == ActivityEntityType.ProjectMember)
            .AffectedMember!.DisplayName.Should().Be("Current Member");
        var ownership = after.Items.Single(item => item.Id == transfer.Id);
        ownership.PreviousOwner!.DisplayName.Should().Be("Current Owner");
        ownership.NewOwner!.DisplayName.Should().Be("Current Member");
        ownership.FieldChanges.Single().OldValue.Should().Be(owner.UserId);
        ownership.FieldChanges.Single().NewValue.Should().Be(member.UserId);
        ownership.Project!.Name.Should().Be("Historical Project");
        // Leaving removes read access, but does not prevent names from resolving for authorized readers.
        Authenticate(client, member.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task History_EnforcesProjectReadAccessAndPagination()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var owner = await RegisterAsync(client);
        var member = await RegisterAsync(client);
        var outsider = await RegisterAsync(client);
        await using var db = CreateKanbanDbContext();
        var project = new Project("Project", "Description", owner.UserId);
        project.AddMember(member.UserId);
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var endpoint = $"/api/projects/{project.Id}/activities";
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Authenticate(client, outsider.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, member.Token);
        (await GetJsonAsync<ActivityPageResponse>(client, endpoint)).Items.Should().BeEmpty();
        project.Deactivate();
        await db.SaveChangesAsync();
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Authenticate(client, owner.Token);
        (await client.GetAsync(endpoint)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync(endpoint + "?pageSize=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync(endpoint + "?pageSize=101")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/api/projects/{Guid.NewGuid()}/activities")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
