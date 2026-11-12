using FluentAssertions;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ActivityReadRepositoryTests : IntegrationTestBase
{
    public ActivityReadRepositoryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Read_HandlesMissingAccountsAndSystemActors_AndPagesOnlyRequestedProject(string? displayName)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var actor = new ApplicationUser { Id = "actor", UserName = "Current Login", Email = "actor@example.com" };
        identity.Users.Add(actor);
        identity.Entry(actor).Property(user => user.DisplayName).CurrentValue = displayName;
        await identity.SaveChangesAsync();
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        var otherProject = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Other");
        var now = DateTime.UtcNow;
        db.Activities.AddRange(
            new Activity(ActivityEventType.MembershipRemoved, new("deleted-member"), "actor", now, project: project),
            new Activity(ActivityEventType.ProjectUpdated, project, "deleted-actor", now.AddSeconds(-1), project: project),
            new Activity(ActivityEventType.ProjectUpdated, project, null, now.AddSeconds(-2), project: project),
            new Activity(ActivityEventType.ProjectCreated, otherProject, "actor", now.AddSeconds(1), project: otherProject));
        await db.SaveChangesAsync();
        var repository = new ActivityReadRepository(db, identity);
        var first = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 2, null, default);
        first.HasMore.Should().BeTrue();
        first.NextCursor.Should().NotBeNull();
        first.Items[0].Actor.Should().Be(new ActivityUserResponse("actor", "Current Login", "actor@example.com"));
        first.Items[0].AffectedMember!.DisplayName.Should().Be("Deleted User");
        first.Items[0].AffectedMember!.Email.Should().BeNull();
        first.Items[1].Actor!.DisplayName.Should().Be("Deleted User");
        first.Items[1].Actor.Email.Should().BeNull();
        var second = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 2, first.NextCursor, default);
        second.Items.Should().ContainSingle().Which.Actor.Should().Be(new ActivityUserResponse(null, "System"));
        second.HasMore.Should().BeFalse();
        second.NextCursor.Should().BeNull();
    }
}
