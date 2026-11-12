using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.ProjectMembers.AddMember;
using KanbanCore.Application.Features.ProjectMembers.AddMembers;
using KanbanCore.Application.Features.ProjectMembers.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Remove;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class MembershipActivityTests : IntegrationTestBase
{
    public MembershipActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Fact]
    public async Task AddRemoveRejoin_PreserveHistoryRolesContextAndCurrentUserReferences()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        using var services = Services(db, identity);
        await services.GetRequiredService<AddProjectMemberHandler>().HandleAsync(project.Id, "member", default);
        db.ChangeTracker.Clear();
        await services.GetRequiredService<RemoveProjectMemberHandler>().HandleAsync(project.Id, "member", default);
        db.ChangeTracker.Clear();
        await services.GetRequiredService<RemoveProjectMemberHandler>().HandleAsync(project.Id, "member", default);

        await using var observer = CreateKanbanDbContext();
        var history = await observer.Activities.OrderBy(activity => activity.OccurredAt).ToListAsync();
        history.Select(activity => activity.EventType).Should().Equal(
            ActivityEventType.MembershipAdded, ActivityEventType.MembershipRemoved);
        history.Should().OnlyContain(activity => activity.ActorUserId == "owner" &&
            activity.EntityId == "member" && activity.Entity.Name == null &&
            activity.ProjectId == project.Id && activity.Project!.Name == "Project");
        history[0].FieldChanges.Should().ContainSingle().Which.NewValue.Should().Be("Member");
        history[0].FieldChanges[0].OldValue.Should().BeNull();
        history[1].FieldChanges.Should().ContainSingle().Which.OldValue.Should().Be("Member");
        history[1].FieldChanges[0].NewValue.Should().BeNull();
        (await observer.ProjectMembers.SingleAsync(member => member.UserId == "member")).IsActive.Should().BeFalse();

        foreach (var user in await identity.Users.ToListAsync())
            user.SetDisplayName("Renamed " + user.Id);
        await identity.SaveChangesAsync();
        // Resolve both references independently of active project membership.
        var users = services.GetRequiredService<IUserService>();
        (await users.GetUserDetailsAsync(history[0].ActorUserId!, default)).DisplayName.Should().Be("Renamed owner");
        (await users.GetUserDetailsAsync(history[0].EntityId, default)).DisplayName.Should().Be("Renamed member");

        db.ChangeTracker.Clear();
        await services.GetRequiredService<ReactivateProjectMemberHandler>().HandleAsync(project.Id, "member", default);
        var rejoined = await observer.Activities.SingleAsync(activity => activity.EventType == ActivityEventType.MembershipActivated);
        rejoined.FieldChanges.Should().ContainSingle().Which.NewValue.Should().Be(bool.TrueString);
        (await observer.Activities.CountAsync()).Should().Be(3);
    }

    [Fact]
    public async Task BulkAdd_RecordsOnlySuccessfulDistinctMembers()
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        using var services = Services(db, identity);
        await services.GetRequiredService<AddProjectMembersHandler>().HandleAsync(project.Id,
            new(["member", "member", "owner", "missing", "inactive"]), default);
        db.ChangeTracker.Clear();
        await services.GetRequiredService<AddProjectMembersHandler>().HandleAsync(project.Id,
            new(["member", "owner"]), default);
        var activity = await db.Activities.SingleAsync();
        activity.EntityId.Should().Be("member");
        activity.EventType.Should().Be(ActivityEventType.MembershipAdded);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("missing")]
    [InlineData("inactive")]
    [InlineData("limit")]
    [InlineData("duplicate")]
    [InlineData("unauthorized")]
    [InlineData("inactive-project")]
    public async Task FailedAdd_ProducesNoActivity(string failure)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        if (failure == "limit") {
            var other = new Project("Other", "Description", "other-owner");
            other.AddMember("member");
            db.Add(other);
        }
        if (failure == "duplicate") project.AddMember("member");
        if (failure == "inactive-project") project.Deactivate();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        using var services = Services(db, identity, actor: failure == "unauthorized" ? "outsider" : "owner", limit: 1);
        var target = failure is "owner" or "missing" or "inactive" ? failure : "member";
        var operation = () => services.GetRequiredService<AddProjectMemberHandler>().HandleAsync(project.Id, target, default);
        await operation.Should().ThrowAsync<Exception>();
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("rejoin")]
    public async Task RecordingFailure_RollsBackMembershipAndDiscardsAbandonedActivity(string operation)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        if (operation != "add") project.AddMember("member");
        if (operation == "rejoin") project.RemoveMember("member");
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        using var services = Services(db, identity, recorder: new FailingRecorder(Recorder(db)));
        var act = () => OperateAsync(services, project.Id, operation);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Recording failed.");
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        var member = await observer.ProjectMembers.SingleOrDefaultAsync(item => item.UserId == "member");
        if (operation == "add") member.Should().BeNull();
        else member!.IsActive.Should().Be(operation == "remove");
    }

    [Theory]
    [InlineData("add", true)]
    [InlineData("add", false)]
    [InlineData("remove", true)]
    [InlineData("remove", false)]
    [InlineData("rejoin", true)]
    [InlineData("rejoin", false)]
    public async Task UncertainCommit_ProducesOneActivityAndOneMembershipTransition(string operation, bool committed)
    {
        await using var identity = CreateAppDbContext();
        Guid projectId;
        await using (var seed = CreateKanbanDbContext()) {
            var project = await SeedAsync(seed, identity);
            projectId = project.Id;
            if (operation != "add") project.AddMember("member");
            if (operation == "rejoin") project.RemoveMember("member");
            await seed.SaveChangesAsync();
        }
        var fault = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure()).AddInterceptors(fault).Options;
        await using var db = new KanbanDbContext(options);
        using var services = Services(db, identity);
        await OperateAsync(services, projectId, operation);
        fault.Injected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.ProjectMembers.SingleAsync(member => member.UserId == "member")).IsActive.Should().Be(operation != "remove");
    }

    [Theory]
    [InlineData("remove", "owner")]
    [InlineData("remove", "missing")]
    [InlineData("remove", "unauthorized")]
    [InlineData("rejoin", "active")]
    [InlineData("rejoin", "inactive")]
    [InlineData("rejoin", "limit")]
    public async Task FailedRemovalOrRejoin_ProducesNoActivity(string operation, string failure)
    {
        await using var db = CreateKanbanDbContext();
        await using var identity = CreateAppDbContext();
        var project = await SeedAsync(db, identity);
        project.AddMember("member");
        if (operation == "rejoin" && failure != "active") project.RemoveMember("member");
        if (failure == "inactive") {
            var user = await identity.Users.SingleAsync(user => user.Id == "member");
            user.Deactivate();
            await identity.SaveChangesAsync();
        }
        if (failure == "limit") {
            var other = new Project("Other", "Description", "other-owner");
            other.AddMember("member");
            db.Add(other);
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        using var services = Services(db, identity, actor: failure == "unauthorized" ? "outsider" : "owner", limit: 1);
        var target = failure is "owner" or "missing" ? failure : "member";
        Func<Task> act;
        if (operation == "remove")
            act = () => services.GetRequiredService<RemoveProjectMemberHandler>().HandleAsync(project.Id, target, default);
        else
            act = () => services.GetRequiredService<ReactivateProjectMemberHandler>().HandleAsync(project.Id, target, default);
        await act.Should().ThrowAsync<Exception>();
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task LostAcknowledgement_VerifiesOwnActivityEvenAfterMemberLeaves()
    {
        await using var identity = CreateAppDbContext();
        Guid projectId;
        await using (var seed = CreateKanbanDbContext())
            projectId = (await SeedAsync(seed, identity)).Id;
        var fault = new UncertainCommit(true, async () => {
            await using var otherDb = CreateKanbanDbContext();
            var project = await otherDb.Projects.Include(item => item.Members).SingleAsync();
            project.RemoveMember("member");
            await otherDb.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure()).AddInterceptors(fault).Options;
        await using var db = new KanbanDbContext(options);
        using var services = Services(db, identity);
        await OperateAsync(services, projectId, "add");
        fault.Injected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).EventType.Should().Be(ActivityEventType.MembershipAdded);
        (await observer.ProjectMembers.SingleAsync(member => member.UserId == "member")).IsActive.Should().BeFalse();
        await observer.ProjectMembers.Where(member => member.UserId == "member").ExecuteDeleteAsync();
        (await observer.Activities.CountAsync()).Should().Be(1);
    }

    private static Task OperateAsync(ServiceProvider services, Guid projectId, string operation) => operation switch {
        "add" => services.GetRequiredService<AddProjectMemberHandler>().HandleAsync(projectId, "member", default),
        "remove" => services.GetRequiredService<RemoveProjectMemberHandler>().HandleAsync(projectId, "member", default),
        "rejoin" => services.GetRequiredService<ReactivateProjectMemberHandler>().HandleAsync(projectId, "member", default),
        _ => throw new ArgumentException(nameof(operation))
    };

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
        return services.BuildServiceProvider();
    }

    private static async Task<Project> SeedAsync(KanbanDbContext db, AppDbContext identity)
    {
        foreach (var id in new[] { "owner", "member", "inactive" }) {
            var user = new ApplicationUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant(),
                Email = id + "@test.com", NormalizedEmail = id.ToUpperInvariant() + "@TEST.COM", EmailConfirmed = true };
            user.SetDisplayName(id);
            if (id == "inactive") user.Deactivate();
            identity.Add(user);
        }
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
