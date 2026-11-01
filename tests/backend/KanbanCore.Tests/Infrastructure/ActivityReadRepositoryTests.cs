using FluentAssertions;
using KanbanCore.Application.Features.Activities.GetProjectList;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Tests.Infrastructure;

public sealed class ActivityReadRepositoryTests
{
    [Fact]
    public async Task Read_ResolvesRenamedActorsMembersAndOwners_WithoutChangingHistory()
    {
        await using var db = new KanbanDbContext(new DbContextOptionsBuilder<KanbanDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var identity = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var owner = new ApplicationUser { Id = "owner", UserName = "owner-login" };
        var member = new ApplicationUser { Id = "member", UserName = "member-login" };
        owner.SetDisplayName("Original Owner");
        member.SetDisplayName("Original Member");
        identity.Users.AddRange(owner, member);
        await identity.SaveChangesAsync();
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Historical Project");
        var membership = new Activity(ActivityEventType.MembershipRemoved, new("member"), "owner", DateTime.UtcNow,
            project: project, fieldChanges: [new(ActivityFieldNames.ProjectMember.ProjectRole, "Member", null)]);
        var transfer = new Activity(ActivityEventType.ProjectOwnershipTransferred, project, "owner", DateTime.UtcNow,
            project: project, fieldChanges: [new(ActivityFieldNames.Project.OwnerUserId, "owner", "member")]);
        db.Activities.AddRange(membership, transfer);
        await db.SaveChangesAsync();
        var repository = new ActivityReadRepository(db, identity);
        var first = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 1, 20, default);
        first.Items.Single(item => item.Id == membership.Id).AffectedMember!.DisplayName.Should().Be("Original Member");

        owner.SetDisplayName("Current Owner");
        member.SetDisplayName("Current Member");
        member.Deactivate();
        await identity.SaveChangesAsync();
        var current = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 1, 20, default);
        current.Items.Should().OnlyContain(item => item.Actor!.DisplayName == "Current Owner");
        current.Items.Single(item => item.Id == membership.Id).AffectedMember!.DisplayName.Should().Be("Current Member");
        var ownership = current.Items.Single(item => item.Id == transfer.Id);
        ownership.PreviousOwner!.Should().Be(new ActivityUserResponse("owner", "Current Owner"));
        ownership.NewOwner!.DisplayName.Should().Be("Current Member");
        ownership.FieldChanges.Single().OldValue.Should().Be("owner");
        ownership.FieldChanges.Single().NewValue.Should().Be("member");
        ownership.FieldChanges.Single().OldValueLabel.Should().BeNull();
        current.Items.Should().OnlyContain(item => item.Project!.Name == "Historical Project");
        db.ChangeTracker.Entries<Activity>().Should().OnlyContain(entry => entry.State == EntityState.Unchanged);
    }

    [Fact]
    public async Task Read_HandlesMissingAccountsAndSystemActors_AndPagesOnlyRequestedProject()
    {
        await using var db = new KanbanDbContext(new DbContextOptionsBuilder<KanbanDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var identity = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        identity.Users.Add(new ApplicationUser { Id = "actor", UserName = "Current Login" });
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
        var first = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 1, 2, default);
        first.TotalCount.Should().Be(3);
        first.TotalPages.Should().Be(2);
        first.Items[0].Actor!.DisplayName.Should().Be("Current Login");
        first.Items[0].AffectedMember!.DisplayName.Should().Be("Deleted User");
        first.Items[1].Actor!.DisplayName.Should().Be("Deleted User");
        var second = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 2, 2, default);
        second.Items.Should().ContainSingle().Which.Actor.Should().Be(new ActivityUserResponse(null, "System"));
        (await repository.GetProjectPageAsync(Guid.Parse(project.Id), 3, 2, default)).Items.Should().BeEmpty();
        (await repository.GetProjectPageAsync(Guid.Parse(project.Id), int.MaxValue, 100, default)).Items.Should().BeEmpty();
    }
    [Fact]
    public async Task Read_WhenActorLookupFails_PropagatesFailureInsteadOfReturningDeletedUser()
    {
        await using var db = new KanbanDbContext(new DbContextOptionsBuilder<KanbanDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var identity = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        db.Activities.Add(new Activity(ActivityEventType.ProjectCreated, project, "actor", DateTime.UtcNow, project));
        await db.SaveChangesAsync();
        await identity.DisposeAsync();
        var repository = new ActivityReadRepository(db, identity);

        var read = () => repository.GetProjectPageAsync(Guid.Parse(project.Id), 1, 20, default);

        await read.Should().ThrowAsync<ObjectDisposedException>();
    }
}
