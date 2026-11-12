using System.Data.Common;
using System.Globalization;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.Application.Features.Projects.Deactivate;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Infrastructure.Options;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository;

public sealed class ProjectActivityTests : IntegrationTestBase
{
    private AppDbContext? _identity;

    public ProjectActivityTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    public override async Task DisposeAsync()
    {
        if (_identity is not null)
            await _identity.DisposeAsync();
    }

    [Fact]
    public async Task Creation_RecordsExactlyOneActivity_WithoutInitialOwnershipOrMembershipEvents()
    {
        await using var db = CreateKanbanDbContext();
        var response = await Creator(db).HandleAsync(new(" Project ", " Description "), default);
        var created = await db.Projects.Include(project => project.Members).SingleAsync();
        created.Members.Should().ContainSingle().Which.UserId.Should().Be("owner");
        created.UpdateInfo("Later name", "Later description", null, null);
        await db.SaveChangesAsync();

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.ProjectCreated);
        activity.ActorUserId.Should().Be("owner");
        activity.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        activity.Entity.Id.Should().Be(response.Id.ToString());
        activity.Entity.Name.Should().Be("Project");
        activity.ProjectId.Should().Be(response.Id);
        activity.Project!.Name.Should().Be("Project");
        activity.Board.Should().BeNull();
        activity.Task.Should().BeNull();
        activity.FieldChanges.Should().BeEmpty();
        response.Description.Should().Be("Description");
    }

    [Theory]
    [InlineData("Name")]
    [InlineData("Description")]
    [InlineData("StartDate")]
    [InlineData("EndDate")]
    public async Task Update_RecordsOnlyChangedFields_UsingPersistedDatePrecision(string field)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        var request = Request(project);
        request = field switch {
            "Name" => request with { Name = " Renamed " },
            "Description" => request with { Description = " New description " },
            "StartDate" => request with { StartDate = project.StartDate!.Value.AddDays(1).AddTicks(19) },
            "EndDate" => request with { EndDate = project.StartDate!.Value.AddDays(3).AddTicks(19) },
            _ => throw new ArgumentException(nameof(field))
        };

        await Updater(db).HandleAsync(project.Id, request, default);
        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Projects.SingleAsync();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(ActivityEventType.ProjectUpdated);
        activity.Project!.Name.Should().Be(persisted.Name);
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be(field);
        switch (field) {
            case "Name":
                change.OldValue.Should().Be("Project");
                change.NewValue.Should().Be("Renamed");
                break;
            case "Description":
                change.OldValue.Should().Be("Description");
                change.NewValue.Should().Be("New description");
                break;
            case "StartDate":
                change.OldValue.Should().Be(project.StartDate!.Value.ToString("O", CultureInfo.InvariantCulture));
                change.NewValue.Should().Be(persisted.StartDate!.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
            case "EndDate":
                change.OldValue.Should().BeNull();
                change.NewValue.Should().Be(persisted.EndDate!.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
        }
    }

    [Fact]
    public async Task CombinedUpdates_PreserveHistoricalNamesAndValues_IncludingClearedDates()
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        await Updater(db).HandleAsync(project.Id,
            new("First rename", "First description", project.StartDate!.Value.AddDays(1), project.StartDate.Value.AddDays(3), project.Version), default);
        db.ChangeTracker.Clear();
        var firstId = (await db.Activities.SingleAsync()).Id;
        var current = await db.Projects.SingleAsync();
        await Updater(db).HandleAsync(project.Id,
            Request(current) with { Name = "Second rename", Description = "Second description", StartDate = null, EndDate = null }, default);

        await using var observer = CreateKanbanDbContext();
        var first = await observer.Activities.SingleAsync(activity => activity.Id == firstId);
        first.Project!.Name.Should().Be("First rename");
        first.Entity.Name.Should().Be("First rename");
        first.FieldChanges.Should().HaveCount(4);
        first.FieldChanges.Single(change => change.FieldName == "Name").OldValue.Should().Be("Project");
        first.FieldChanges.Single(change => change.FieldName == "Description").NewValue.Should().Be("First description");
        first.FieldChanges.Single(change => change.FieldName == "StartDate").OldValue.Should()
            .Be(project.StartDate.Value.ToString("O", CultureInfo.InvariantCulture));
        var second = await observer.Activities.SingleAsync(activity => activity.Id != firstId);
        second.Project!.Name.Should().Be("Second rename");
        second.FieldChanges.Should().HaveCount(4);
        second.FieldChanges.Single(change => change.FieldName == "Name").OldValue.Should().Be("First rename");
        second.FieldChanges.Single(change => change.FieldName == "EndDate").NewValue.Should().BeNull();
        second.FieldChanges.Single(change => change.FieldName == "StartDate").NewValue.Should().BeNull();
    }

    [Theory]
    [InlineData("deactivate", ActivityEventType.ProjectDeactivated, "True", "False")]
    [InlineData("reactivate", ActivityEventType.ProjectActivated, "False", "True")]
    public async Task Lifecycle_RecordsOneActivity_AndRepeatedRequestsAreNoOps(
        string operation, ActivityEventType eventType, string before, string after)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db, operation == "reactivate");
        await OperateAsync(db, project, operation);
        db.ChangeTracker.Clear();
        var current = await db.Projects.SingleAsync();
        await OperateAsync(db, current, operation);

        await using var observer = CreateKanbanDbContext();
        var activity = await observer.Activities.SingleAsync();
        activity.EventType.Should().Be(eventType);
        activity.ActorUserId.Should().Be("owner");
        activity.Project!.Name.Should().Be("Project");
        var change = activity.FieldChanges.Should().ContainSingle().Subject;
        change.FieldName.Should().Be("IsActive");
        change.OldValue.Should().Be(before);
        change.NewValue.Should().Be(after);
        var persisted = await observer.Projects.SingleAsync();
        persisted.IsActive.Should().Be(bool.Parse(after));
        persisted.DeactivatedAt.HasValue.Should().Be(!persisted.IsActive);
        persisted.Version.Should().Be(current.Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EffectiveNoOp_ProducesNoActivity(bool subMicrosecondDifference)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        var request = Request(project) with { Name = " Project ", Description = " Description " };
        if (subMicrosecondDifference)
            request = request with { StartDate = project.StartDate!.Value.AddTicks(1) };
        var update = () => Updater(db).HandleAsync(project.Id, request, default);
        await update.Should().ThrowAsync<InvalidInputException>().WithMessage("No changes detected.");
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
        (await db.Projects.AsNoTracking().SingleAsync()).Version.Should().Be(project.Version);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("reactivate")]
    public async Task UnauthorizedOperations_ProduceNoActivity(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db, operation == "reactivate");
        var act = () => OperateAsync(db, project, operation, actor: "other");
        await act.Should().ThrowAsync<NotFoundException>();
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
        (await db.Projects.AsNoTracking().SingleAsync()).Version.Should().Be(project.Version);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("reactivate")]
    public async Task StaleVersion_RollsBackMutationAndActivity(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db, operation == "reactivate");
        var concurrent = await db.Projects.SingleAsync();
        if (!concurrent.IsActive)
            concurrent.Activate();
        concurrent.UpdateInfo("Concurrent name", concurrent.Description, concurrent.StartDate, null);
        if (operation == "reactivate")
            concurrent.Deactivate();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var act = () => OperateAsync(db, project, operation);
        await act.Should().ThrowAsync<ConcurrencyException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        var persisted = await observer.Projects.SingleAsync();
        persisted.Name.Should().Be("Concurrent name");
        persisted.IsActive.Should().Be(operation != "reactivate");
    }

    [Theory]
    [InlineData("create", "blank")]
    [InlineData("update", "blank")]
    [InlineData("create", "invalid dates")]
    [InlineData("update", "invalid dates")]
    [InlineData("update", "inactive")]
    public async Task InvalidOperations_ProduceNoActivity(string operation, string failure)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db, failure == "inactive");
        var name = failure == "blank" ? " " : "New project";
        var start = DateTime.UtcNow.Date;
        var end = failure == "invalid dates" ? start.AddDays(-1) : start.AddDays(1);
        Func<Task> act = operation == "create"
            ? () => Creator(db).HandleAsync(new(name, "Description", start, end), default)
            : () => Updater(db).HandleAsync(project.Id, new(name, "Description", start, end, project.Version), default);
        if (failure == "inactive")
            await act.Should().ThrowAsync<ConflictException>();
        else
            await act.Should().ThrowAsync<ArgumentException>();

        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
        (await db.Projects.AsNoTracking().SingleAsync()).Version.Should().Be(project.Version);
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    public async Task InvertedDatesWithinOneMicrosecond_AreRejectedWithoutChangesOrActivity(
        string operation, bool normalizedValuesMatchCurrentDates)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        var baseline = project.StartDate!.Value;
        if (normalizedValuesMatchCurrentDates)
        {
            var current = await db.Projects.SingleAsync();
            current.SetDates(baseline, baseline);
            await db.SaveChangesAsync();
            project = current;
            db.ChangeTracker.Clear();
        }

        var start = baseline.AddTicks(9);
        var end = baseline.AddTicks(1);
        Func<Task> act;
        if (operation == "create")
            act = () => Creator(db).HandleAsync(new("New project", "Description", start, end), default);
        else
            act = () => Updater(db).HandleAsync(project.Id, Request(project) with { StartDate = start, EndDate = end }, default);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("EndDate cannot be earlier than StartDate.");
        await db.SaveChangesAsync();

        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(0);
        var persisted = await observer.Projects.SingleAsync();
        persisted.Version.Should().Be(project.Version);
        persisted.StartDate.Should().Be(project.StartDate);
        persisted.EndDate.Should().Be(project.EndDate);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task ValidDatesWithinOneMicrosecond_AreAcceptedAtDatabasePrecision(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        var baseline = project.StartDate!.Value;
        var start = baseline.AddTicks(1);
        var end = baseline.AddTicks(9);
        Guid projectId;
        if (operation == "create")
        {
            var response = await Creator(db).HandleAsync(new("New project", "Description", start, end), default);
            projectId = response.Id;
        }
        else
        {
            await Updater(db).HandleAsync(project.Id, Request(project) with { StartDate = start, EndDate = end }, default);
            projectId = project.Id;
        }

        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Projects.SingleAsync(item => item.Id == projectId);
        persisted.StartDate.Should().Be(baseline);
        persisted.EndDate.Should().Be(baseline);
        var activity = await observer.Activities.SingleAsync();
        activity.ProjectId.Should().Be(projectId);
        if (operation == "update")
        {
            var change = activity.FieldChanges.Should().ContainSingle().Subject;
            change.FieldName.Should().Be("EndDate");
            change.NewValue.Should().Be(baseline.ToString("O", CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task DuplicateNames_ProduceNoActivity(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        db.Projects.Add(new Project("New project", "Other description", "owner"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var act = () => OperateAsync(db, project, operation);
        await act.Should().ThrowAsync<ConflictException>();
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
        (await db.Projects.CountAsync()).Should().Be(2);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("deactivate")]
    [InlineData("reactivate")]
    public async Task ActivityInsertFailure_RollsBackEntireOperation(string operation)
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db, operation == "reactivate");
        var recorder = Recorder(db);
        var duplicateId = Guid.NewGuid();
        recorder.Record(new(ActivityEventType.UserAccountCreated, new("account"), null, ActivityId: duplicateId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var act = () => OperateAsync(db, project, operation, recorder: new DuplicateRecorder(recorder, duplicateId));
        await act.Should().ThrowAsync<ConflictException>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        await db.SaveChangesAsync();
        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Projects.SingleAsync();
        persisted.Name.Should().Be("Project");
        persisted.Version.Should().Be(project.Version);
        persisted.IsActive.Should().Be(operation != "reactivate");
        (await observer.Activities.SingleAsync()).Id.Should().Be(duplicateId);
    }

    [Theory]
    [InlineData("create", false)]
    [InlineData("create", true)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    [InlineData("deactivate", false)]
    [InlineData("deactivate", true)]
    [InlineData("reactivate", false)]
    [InlineData("reactivate", true)]
    public async Task UncertainCommit_RetriesOrVerifiesWithoutDuplicates(string operation, bool committed)
    {
        var failure = new UncertainCommit(committed);
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var project = await SeedAsync(db, operation == "reactivate");
        failure.Enabled = true;
        await OperateAsync(db, project, operation);

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.CountAsync()).Should().Be(1);
        (await observer.Projects.CountAsync()).Should().Be(operation == "create" ? 2 : 1);
    }

    [Fact]
    public async Task Reactivation_LostAcknowledgement_VerifiesHistoryEvenAfterAnotherDeactivation()
    {
        var failure = new UncertainCommit(true, afterCommit: async () => {
            await using var competing = CreateKanbanDbContext();
            var project = await competing.Projects.SingleAsync();
            project.Deactivate();
            await competing.SaveChangesAsync();
        });
        var options = new DbContextOptionsBuilder<KanbanDbContext>()
            .UseNpgsql(ConnectionString, postgres => postgres.EnableRetryOnFailure())
            .AddInterceptors(failure).Options;
        await using var db = new KanbanDbContext(options);
        var project = await SeedAsync(db, inactive: true);
        failure.Enabled = true;
        await OperateAsync(db, project, "reactivate");

        failure.FaultInjected.Should().BeTrue();
        await using var observer = CreateKanbanDbContext();
        (await observer.Activities.SingleAsync()).EventType.Should().Be(ActivityEventType.ProjectActivated);
        (await observer.Projects.SingleAsync()).IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Deactivation_LeavesNonOwnerMembershipInactive_WithoutSeparateMembershipHistory()
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        var current = await db.Projects.Include(item => item.Members).SingleAsync();
        current.AddMember("member");
        await db.SaveChangesAsync();
        await OperateAsync(db, current, "deactivate");

        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Projects.Include(item => item.Members).SingleAsync();
        persisted.Members.Single(member => member.UserId == "member").IsActive.Should().BeFalse();
        persisted.Members.Single(member => member.UserId == "owner").IsActive.Should().BeTrue();
        (await observer.Activities.SingleAsync()).EventType.Should().Be(ActivityEventType.ProjectDeactivated);
    }

    [Fact]
    public async Task Reactivation_PreservesMemberLimitEnforcement_WithoutSeparateMembershipHistory()
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db, inactive: true);
        // Inactive projects can retain active members through existing membership recovery paths.
        var current = await db.Projects.Include(item => item.Members).SingleAsync();
        current.AddMember("member");
        var other = new Project("Other", "Description", "other-owner");
        other.AddMember("member");
        db.Add(other);
        await db.SaveChangesAsync();
        var handler = new ReactivateProjectHandler(new ProjectRepository(db, Identity()),
            new ProjectMemberRepository(db, Identity(), Options.Create(new ProjectOptions { MaxMembershipsPerUser = 1 })),
            new CurrentUser("owner"), Recorder(db));
        await handler.HandleAsync(project.Id, current.Version, default);

        await using var observer = CreateKanbanDbContext();
        var persisted = await observer.Projects.Include(item => item.Members).SingleAsync(item => item.Id == project.Id);
        persisted.IsActive.Should().BeTrue();
        persisted.Members.Single(member => member.UserId == "member").IsActive.Should().BeFalse();
        (await observer.Activities.SingleAsync()).EventType.Should().Be(ActivityEventType.ProjectActivated);
    }

    [Fact]
    public async Task MembershipOwnershipAndInternalDateChanges_DoNotCreateProjectActivities()
    {
        await using var db = CreateKanbanDbContext();
        var project = await SeedAsync(db);
        var current = await db.Projects.Include(item => item.Members).SingleAsync();
        current.AddMember("member");
        current.SetDates(DateTime.UtcNow.Date, null);
        await db.SaveChangesAsync();
        current.TransferOwnership("member");
        await db.SaveChangesAsync();
        (await db.Activities.CountAsync()).Should().Be(0);
    }

    private static ActivityRecorder Recorder(KanbanDbContext db) => new(new ActivityRepository(db), TimeProvider.System);

    private AppDbContext Identity() => _identity ??= CreateAppDbContext();

    private CreateProjectHandler Creator(KanbanDbContext db, IActivityRecorder? recorder = null)
        => new(new ProjectRepository(db, Identity()), new CurrentUser("owner"), recorder ?? Recorder(db), new KanbanUnitOfWork(db));

    private UpdateProjectHandler Updater(KanbanDbContext db, string actor = "owner", IActivityRecorder? recorder = null)
        => new(new ProjectRepository(db, Identity()), new CurrentUser(actor), recorder ?? Recorder(db), new KanbanUnitOfWork(db));

    private static UpdateProjectRequest Request(Project project)
        => new(project.Name, project.Description, project.StartDate, project.EndDate, project.Version);

    private async Task OperateAsync(KanbanDbContext db, Project project, string operation, string actor = "owner",
        IActivityRecorder? recorder = null)
    {
        switch (operation) {
            case "create":
                await Creator(db, recorder).HandleAsync(new("New project", "New description"), default);
                break;
            case "update":
                await Updater(db, actor, recorder).HandleAsync(project.Id, Request(project) with { Name = "New project" }, default);
                break;
            case "deactivate":
                await new DeactivateProjectHandler(new ProjectRepository(db, Identity()), new CurrentUser(actor),
                    recorder ?? Recorder(db), new KanbanUnitOfWork(db)).HandleAsync(project.Id, project.Version, default);
                break;
            case "reactivate":
                await new ReactivateProjectHandler(new ProjectRepository(db, Identity()),
                    new ProjectMemberRepository(db, Identity(), Options.Create(new ProjectOptions())),
                    new CurrentUser(actor), recorder ?? Recorder(db)).HandleAsync(project.Id, project.Version, default);
                break;
            default:
                throw new ArgumentException(nameof(operation));
        }
    }

    private static async Task<Project> SeedAsync(KanbanDbContext db, bool inactive = false)
    {
        var project = new Project("Project", "Description", "owner", DateTime.UtcNow.Date);
        if (inactive)
            project.Deactivate();
        db.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return project;
    }

    private sealed class CurrentUser : ICurrentUser
    {
        private readonly string _userId;

        public CurrentUser(string userId)
        {
            _userId = userId;
        }

        public string UserId => _userId;
    }

    private sealed class DuplicateRecorder : IActivityRecorder
    {
        private readonly IActivityRecorder _recorder;
        private readonly Guid _id;

        public DuplicateRecorder(IActivityRecorder recorder, Guid id)
        {
            _recorder = recorder;
            _id = id;
        }

        public void Record(RecordActivityRequest request) => _recorder.Record(request with { ActivityId = _id });
        public Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct) => _recorder.IsRecordedAsync(activityId, ct);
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

        public bool Enabled { get; set; }
        public bool FaultInjected { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && !_committed) {
                FaultInjected = true;
                await transaction.RollbackAsync(cancellationToken);
                throw new NpgsqlException("Simulated failed commit.", new IOException());
            }
            return result;
        }

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Enabled && !FaultInjected && _committed) {
                FaultInjected = true;
                if (_afterCommit is not null)
                    await _afterCommit();
                throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
            }
        }
    }
}
