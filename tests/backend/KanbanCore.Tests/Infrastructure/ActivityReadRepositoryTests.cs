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
    [Theory]
    [InlineData("Grace Hopper", "grace-login", "grace@example.com", "Grace Hopper")]
    [InlineData(null, "grace-login", "grace@example.com", "grace-login")]
    [InlineData("  ", "grace-login", "grace@example.com", "grace-login")]
    [InlineData(null, null, "grace@example.com", "grace@example.com")]
    [InlineData(null, "  ", "grace@example.com", "grace@example.com")]
    [InlineData(null, null, null, "No Display Name")]
    public async Task Read_ResolvesUserLabelsWithDisplayNameThenUserNameThenEmail(
        string? displayName, string? userName, string? email, string expectedLabel)
    {
        await using var db = new KanbanDbContext(new DbContextOptionsBuilder<KanbanDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var identity = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new ApplicationUser { Id = "member", UserName = userName, Email = email };
        identity.Users.Add(user);
        identity.Entry(user).Property(profile => profile.DisplayName).CurrentValue = displayName;
        await identity.SaveChangesAsync();
        var project = new ActivityEntitySnapshot(Guid.NewGuid().ToString(), "Project");
        db.Activities.Add(new Activity(ActivityEventType.MembershipAdded, new("member"), "member", DateTime.UtcNow, project: project));
        await db.SaveChangesAsync();

        var page = await new ActivityReadRepository(db, identity)
            .GetProjectPageAsync(Guid.Parse(project.Id), 20, null, default);

        var item = page.Items.Should().ContainSingle().Which;
        item.Actor.DisplayName.Should().Be(expectedLabel);
        item.AffectedMember!.DisplayName.Should().Be(expectedLabel);
        item.Entity.Id.Should().Be("member");
    }

    [Fact]
    public async Task Read_ResolvesRenamedActorsMembersAndOwners_WithoutChangingHistory()
    {
        await using var db = new KanbanDbContext(new DbContextOptionsBuilder<KanbanDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var identity = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var owner = new ApplicationUser { Id = "owner", UserName = "owner-login", Email = "owner@example.com" };
        var member = new ApplicationUser { Id = "member", UserName = "member-login", Email = "member@example.com" };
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
        var first = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 20, null, default);
        first.Items.Single(item => item.Id == membership.Id).AffectedMember!.DisplayName.Should().Be("Original Member");

        owner.SetDisplayName("Current Owner");
        owner.Email = "current-owner@example.com";
        member.SetDisplayName("Current Member");
        member.Deactivate();
        await identity.SaveChangesAsync();
        var current = await repository.GetProjectPageAsync(Guid.Parse(project.Id), 20, null, default);
        current.Items.Should().OnlyContain(item => item.Actor!.DisplayName == "Current Owner");
        current.Items.Single(item => item.Id == membership.Id).AffectedMember!.DisplayName.Should().Be("Current Member");
        current.Items.Single(item => item.Id == membership.Id).AffectedMember!.Email.Should().Be("member@example.com");
        var ownership = current.Items.Single(item => item.Id == transfer.Id);
        ownership.Actor.Should().Be(new ActivityUserResponse("owner", "Current Owner", "current-owner@example.com"));
        ownership.PreviousOwner!.Should().Be(new ActivityUserResponse("owner", "Current Owner", "current-owner@example.com"));
        ownership.NewOwner!.DisplayName.Should().Be("Current Member");
        ownership.NewOwner.Email.Should().Be("member@example.com");
        ownership.FieldChanges.Single().OldValue.Should().Be("owner");
        ownership.FieldChanges.Single().NewValue.Should().Be("member");
        ownership.FieldChanges.Single().OldValueLabel.Should().BeNull();
        current.Items.Should().OnlyContain(item => item.Project!.Name == "Historical Project");
        db.ChangeTracker.Entries<Activity>().Should().OnlyContain(entry => entry.State == EntityState.Unchanged);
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

        var read = () => repository.GetProjectPageAsync(Guid.Parse(project.Id), 20, null, default);

        await read.Should().ThrowAsync<ObjectDisposedException>();
    }
}
