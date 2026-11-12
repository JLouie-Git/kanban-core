using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Admin.Projects.Transfer;
using KanbanCore.Application.Features.Projects.Transfer;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ProjectGovernanceActivityTests : IntegrationTestBase
{
    public ProjectGovernanceActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdminTransfer_ReactivatesFormerMemberWithoutDuplicateMembershipActivity(bool inactiveProject)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        project.AddMember("member");
        project.RemoveMember("member");
        if (inactiveProject) project.Deactivate();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        using var services = Services(db, identity, "admin");
        await TransferAsync(services, project.Id, true);
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).EventType.Should().Be(ActivityEventType.ProjectOwnershipTransferred);
        var member = await observer.ProjectMembers.SingleAsync(item => item.UserId == "member");
        member.IsActive.Should().BeTrue();
        member.ProjectRole.Should().Be("Owner");
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task Transfer_RecordsOneEventIncludingMembershipSideEffects(bool admin, bool inactiveProject, bool ownerAtLimit)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        // Admin transfer adds a missing member; owner transfer promotes an existing member.
        if (!admin) project.AddMember("member");
        if (ownerAtLimit) {
            var other = new Project("Other", "Description", "outsider");
            other.AddMember("owner");
            db.Add(other);
        }
        if (inactiveProject) project.Deactivate();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var actor = admin ? "admin" : "owner";
        using var services = Services(db, identity, actor, limit: 1);
        await TransferAsync(services, project.Id, admin);

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.ProjectOwnershipTransferred);
        activity.Action.Should().Be(ActivityAction.Updated);
        activity.EntityType.Should().Be(ActivityEntityType.Project);
        activity.IsSignificantTaskActivity.Should().BeFalse();
        activity.ActorUserId.Should().Be(actor);
        activity.ProjectId.Should().Be(project.Id);
        activity.EntityId.Should().Be(project.Id.ToString());
        activity.Project!.Name.Should().Be("Project");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be(KanbanCore.Domain.Constants.ActivityFieldNames.Project.OwnerUserId);
        change.OldValue.Should().Be("owner");
        change.NewValue.Should().Be("member");
        change.OldValueLabel.Should().BeNull();
        change.NewValueLabel.Should().BeNull();
        var saved = await observer.Projects.Include(item => item.Members).SingleAsync(item => item.Id == project.Id);
        saved.OwnerUserId.Should().Be("member");
        saved.Members.Single(item => item.UserId == "member").ProjectRole.Should().Be("Owner");
        saved.Members.Single(item => item.UserId == "owner").IsActive.Should().Be(!ownerAtLimit && !inactiveProject);

        foreach (var user in await identity.Users.ToListAsync()) user.SetDisplayName("Renamed " + user.Id);
        await identity.SaveChangesAsync();
        var users = services.GetRequiredService<IUserService>();
        foreach (var id in new[] { activity.ActorUserId!, change.OldValue!, change.NewValue! }.Distinct())
            (await users.GetUserDetailsAsync(id, default)).DisplayName.Should().Be("Renamed " + id);
    }

    [Theory]
    [InlineData(false, "owner")]
    [InlineData(true, "owner")]
    [InlineData(false, "missing")]
    [InlineData(true, "missing")]
    [InlineData(false, "inactive")]
    [InlineData(true, "inactive")]
    [InlineData(false, "outsider")]
    [InlineData(false, "inactive-member")]
    [InlineData(false, "unauthorized")]
    [InlineData(true, "unauthorized")]
    public async Task RejectedTransfer_RecordsNothingAndPreservesOwner(bool admin, string failure)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        project.AddMember("member");
        project.AddMember("inactive");
        if (failure == "inactive-member") project.RemoveMember("member");
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var actor = admin ? "admin" : "owner";
        if (failure == "unauthorized") actor = "outsider";
        using var services = Services(db, identity, actor);
        var target = failure is "inactive-member" or "unauthorized" ? "member" : failure;
        var act = () => TransferAsync(services, project.Id, admin, target);
        await act.Should().ThrowAsync<Exception>();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Projects.SingleAsync()).OwnerUserId.Should().Be("owner");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordingFailure_RollsBackTransferAndDiscardsHistory(bool admin)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        if (!admin) project.AddMember("member");
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        using var services = Services(db, identity, admin ? "admin" : "owner", recorder: new FailingRecorder(Recorder(db)));
        var act = () => TransferAsync(services, project.Id, admin);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Recording failed.");
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        (await observer.Projects.SingleAsync()).OwnerUserId.Should().Be("owner");
        (await observer.ProjectMembers.SingleAsync(item => item.UserId == "owner")).ProjectRole.Should().Be("Owner");
        (await observer.ProjectMembers.AnyAsync(item => item.UserId == "member")).Should().Be(!admin);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UncertainCommit_RecordsExactlyOneTransfer(bool admin, bool committed)
    {
        await using var identity = CreateAppDbContext();
        Guid projectId;
        await using (var seed = CreateKanbanDbContext()) {
            var project = await SeedAsync(seed, identity);
            project.AddMember("member");
            await seed.SaveChangesAsync();
            projectId = project.Id;
        }
        var fault = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure()).AddInterceptors(fault).Options;
        await using var db = new KanbanDbContext(options);
        using var services = Services(db, identity, admin ? "admin" : "owner");
        await TransferAsync(services, projectId, admin);
        fault.Injected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.Projects.SingleAsync()).OwnerUserId.Should().Be("member");
    }

    [Fact]
    public async Task LostAcknowledgement_VerifiesActivityAfterAnotherTransfer()
    {
        await using var identity = CreateAppDbContext();
        Guid projectId;
        await using (var seed = CreateKanbanDbContext()) {
            var project = await SeedAsync(seed, identity);
            project.AddMember("member");
            await seed.SaveChangesAsync();
            projectId = project.Id;
        }
        var fault = new UncertainCommit(true, async () => {
            await using var otherDb = CreateKanbanDbContext();
            await using var otherIdentity = CreateAppDbContext();
            using var otherServices = Services(otherDb, otherIdentity, "admin");
            await TransferAsync(otherServices, projectId, true, "outsider");
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure()).AddInterceptors(fault).Options;
        await using var db = new KanbanDbContext(options);
        using var services = Services(db, identity);
        await TransferAsync(services, projectId, false);
        fault.Injected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        var history = await observer.Activities.OrderBy(item => item.OccurredAt).ToListAsync();
        history.Should().HaveCount(2);
        history[0].FieldChanges.Single().OldValue.Should().Be("owner");
        history[0].FieldChanges.Single().NewValue.Should().Be("member");
        history[1].FieldChanges.Single().OldValue.Should().Be("member");
        history[1].FieldChanges.Single().NewValue.Should().Be("outsider");
    }

    private static Task TransferAsync(ServiceProvider services, Guid projectId, bool admin, string target = "member")
    {
        if (admin)
            return services.GetRequiredService<TransferProjectOwnershipHandler>()
                .HandleAsync(projectId, target, default);
        return services.GetRequiredService<TransferProjectOwnerHandler>()
            .HandleAsync(projectId, new(target), default);
    }

    private sealed class SecurityEvents : ISecurityEventWriter
    {
        public void Write(SecurityEvent securityEvent) { }
    }
    private static ActivityRecorder Recorder(KanbanDbContext db) => new(new ActivityRepository(db), TimeProvider.System);

    private static ServiceProvider Services(KanbanDbContext db, AppDbContext identity, string actor = "owner",
        int limit = 5, IActivityRecorder? recorder = null)
    {
        var options = Options.Create(new ProjectOptions { MaxMembershipsPerUser = limit });
        var services = new ServiceCollection().AddApplication();
        services.AddSingleton<IProjectRepository>(new ProjectRepository(db, identity));
        services.AddSingleton<IProjectMemberRepository>(new ProjectMemberRepository(db, identity, options));
        services.AddSingleton<IUserService>(new UserService(db, identity, options, new CurrentUser("admin")));
        services.AddSingleton<ICurrentUser>(new CurrentUser(actor));
        services.AddSingleton<IActivityRecorder>(recorder ?? Recorder(db));
        services.AddSingleton<IKanbanUnitOfWork>(new KanbanUnitOfWork(db));
        services.AddSingleton<ISecurityEventWriter>(new SecurityEvents());
        return services.BuildServiceProvider();
    }

    private static async Task<Project> SeedAsync(KanbanDbContext db, AppDbContext identity)
    {
        foreach (var id in new[] { "owner", "member", "inactive", "admin", "outsider" }) {
            var user = new ApplicationUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant(),
                Email = id + "@test.com", NormalizedEmail = id.ToUpperInvariant() + "@TEST.COM", EmailConfirmed = true };
            user.SetDisplayName(id);
            if (id == "inactive") user.Deactivate();
            identity.Add(user);
        }
        var role = new IdentityRole { Id = "admin-role", Name = "Admin", NormalizedName = "ADMIN" };
        identity.Roles.Add(role);
        identity.UserRoles.Add(new IdentityUserRole<string> { UserId = "admin", RoleId = role.Id });
        await identity.SaveChangesAsync();
        var project = new Project("Project", "Description", "owner");
        db.Add(project);
        await db.SaveChangesAsync();
        return project;
    }

    private sealed class CurrentUser : ICurrentUser
    {
        private readonly string _id;

        public CurrentUser(string id)
        {
            _id = id;
        }

        public string UserId => _id;
    }

    private sealed class FailingRecorder : IActivityRecorder
    {
        private readonly IActivityRecorder _recorder;

        public FailingRecorder(IActivityRecorder recorder)
        {
            _recorder = recorder;
        }

        public void Record(RecordActivityRequest request) {
            _recorder.Record(request);
            throw new InvalidOperationException("Recording failed.");
        }
        public Task<bool> IsRecordedAsync(Guid id, CancellationToken ct) => _recorder.IsRecordedAsync(id, ct);
    }

    private sealed class UncertainCommit : DbTransactionInterceptor
    {
        private readonly bool _committed;
        private readonly Func<Task>? _afterCommit;

        public UncertainCommit(bool committed, Func<Task>? afterCommit = null)
        {
            _committed = committed;
            _afterCommit = afterCommit;
        }

        public bool Injected { get; private set; }
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!Injected && !_committed) {
                Injected = true;
                await transaction.RollbackAsync(cancellationToken);
                throw new NpgsqlException("Simulated failed commit.", new IOException());
            }
            return result;
        }
        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!Injected && _committed) {
                Injected = true;
                if (_afterCommit is not null) await _afterCommit();
                throw new NpgsqlException("Simulated lost acknowledgement.", new IOException());
            }
        }
    }
}
