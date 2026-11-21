using Microsoft.Extensions.Options;
using KanbanCore.Infrastructure.Options;
using FluentAssertions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Npgsql;

namespace KanbanCore.IntegrationTests.Repository
{
    public sealed class ProjectMemberRepositoryTests : IntegrationTestBase
    {
        public ProjectMemberRepositoryTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OwnershipCommitVerification_ShouldOnlyConfirmThisTransactionsUpdate(bool ownCommitSucceeded)
        {
            var project = new Project("Commit verification", "Description", "original-owner");
            await using (var seed = CreateKanbanDbContext())
            await using (var users = CreateAppDbContext())
            {
                seed.Projects.Add(project);
                users.Users.Add(CreateUser("target-owner"));
                await users.SaveChangesAsync();
                await seed.SaveChangesAsync();
            }

            var failure = new OwnershipCommitFailure(ownCommitSucceeded, async () =>
            {
                await using var otherDb = CreateKanbanDbContext();
                await using var otherUsers = CreateAppDbContext();
                var otherProject = await otherDb.Projects.Include(p => p.Members).SingleAsync(p => p.Id == project.Id);
                await new ProjectMemberRepository(otherDb, otherUsers, Options.Create(new ProjectOptions())).TransferOwnershipWithDemotedOwnerLimitAsync(
                    otherProject, "target-owner", true, CancellationToken.None);
            });
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
                .AddInterceptors(failure).Options;
            await using var db = new KanbanDbContext(options);
            await using var appDb = CreateAppDbContext();
            var loaded = await db.Projects.Include(p => p.Members).SingleAsync(p => p.Id == project.Id);
            var transfer = () => new ProjectMemberRepository(db, appDb, Options.Create(new ProjectOptions())).TransferOwnershipWithDemotedOwnerLimitAsync(
                loaded, "target-owner", true, CancellationToken.None);

            if (ownCommitSucceeded)
                await transfer.Should().NotThrowAsync();
            else
                await transfer.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("Target user is already the project owner.");

            failure.FaultInjected.Should().BeTrue();
            await using var verification = CreateKanbanDbContext();
            var persisted = await verification.Projects.Include(p => p.Members).SingleAsync(p => p.Id == project.Id);
            persisted.OwnerUserId.Should().Be("target-owner");
            persisted.Members.Single(m => m.UserId == "target-owner").ProjectRole.Should().Be("Owner");
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public async Task ProjectReactivation_ShouldReportOnlyItsOwnTransition(bool ownCommitSucceeded, bool competingActivation)
        {
            var project = new Project("Reactivation commit verification", "Description", "owner");
            project.Deactivate();
            await using (var seed = CreateKanbanDbContext())
            {
                seed.Projects.Add(project);
                await seed.SaveChangesAsync();
            }

            uint? competingVersion = null;
            var failure = new OwnershipCommitFailure(ownCommitSucceeded, async () =>
            {
                if (!competingActivation)
                    return;
                await using var otherDb = CreateKanbanDbContext();
                await using var otherUsers = CreateAppDbContext();
                var otherProject = await otherDb.Projects.Include(p => p.Members).SingleAsync(p => p.Id == project.Id);
                (await new ProjectMemberRepository(otherDb, otherUsers, Options.Create(new ProjectOptions())).ReactivateProjectWithMemberLimitAsync(
                    otherProject, CancellationToken.None)).Should().BeTrue();
                competingVersion = otherProject.Version;
            });
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseNpgsql(ConnectionString, pg => pg.EnableRetryOnFailure())
                .AddInterceptors(failure).Options;
            await using var db = new KanbanDbContext(options);
            await using var appDb = CreateAppDbContext();
            var loaded = await db.Projects.Include(p => p.Members).SingleAsync(p => p.Id == project.Id);

            var changed = await new ProjectMemberRepository(db, appDb, Options.Create(new ProjectOptions())).ReactivateProjectWithMemberLimitAsync(
                loaded, CancellationToken.None);

            changed.Should().Be(!competingActivation);
            failure.FaultInjected.Should().BeTrue();
            await using var verification = CreateKanbanDbContext();
            var persisted = await verification.Projects.SingleAsync(p => p.Id == project.Id);
            persisted.IsActive.Should().BeTrue();
            if (competingActivation)
                persisted.Version.Should().Be(competingVersion!.Value, "a no-change retry must not update the competing activation");
        }

        private sealed class OwnershipCommitFailure : DbTransactionInterceptor
        {
            private readonly bool _ownCommitSucceeded;
            private readonly Func<Task> _competingTransfer;

            public OwnershipCommitFailure(bool ownCommitSucceeded, Func<Task> competingTransfer)
            {
                _ownCommitSucceeded = ownCommitSucceeded;
                _competingTransfer = competingTransfer;
            }

            public bool FaultInjected { get; private set; }

            public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
                DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
                CancellationToken cancellationToken = default)
            {
                if (!FaultInjected && !_ownCommitSucceeded)
                {
                    FaultInjected = true;
                    await transaction.RollbackAsync(cancellationToken);
                    await _competingTransfer();
                    throw new NpgsqlException("Simulated uncertain commit with a competing transfer.", new IOException());
                }
                return result;
            }

            public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                if (!FaultInjected && _ownCommitSucceeded)
                {
                    FaultInjected = true;
                    throw new NpgsqlException("Simulated lost commit acknowledgement.", new IOException());
                }
                return Task.CompletedTask;
            }
        }

        [Theory]
        [InlineData(1, true)]
        [InlineData(8, false)]
        public async Task GetJoinedProjectCountsAsync_ShouldCountOnlyActiveMemberships_OnActiveNonOwnedProjects(int configuredLimit, bool expectedAtLimit)
        {
            const string countedUserId = "Counted-User";
            const string ownerId = "Owner-User";

            await using (var db = CreateKanbanDbContext())
            {
                var activeProject = new Project("Active Project", "Description", ownerId);
                activeProject.AddMember(countedUserId);

                var inactiveProject = new Project("Inactive Project", "Description", "Other-Owner");
                inactiveProject.AddMember(countedUserId);
                inactiveProject.Deactivate();

                var inactiveMembershipProject = new Project("Inactive Membership", "Description", "Another-Owner");
                inactiveMembershipProject.AddMember(countedUserId);
                inactiveMembershipProject.RemoveMember(countedUserId);

                var ownedProject = new Project("Owned Project", "Description", countedUserId);

                db.Projects.AddRange(activeProject, inactiveProject, inactiveMembershipProject, ownedProject);
                await db.SaveChangesAsync();
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));

                var count = await repository.GetJoinedProjectCountsAsync(countedUserId, CancellationToken.None);
                var counts = await repository.GetJoinedProjectCountsAsync(new[] { countedUserId }, CancellationToken.None);

                (await repository.HasReachedProjectLimitAsync(countedUserId, CancellationToken.None))
                    .Should().Be(expectedAtLimit);
                var usersAtLimit = await repository.GetUserIdsAtProjectLimitAsync(
                    new[] { countedUserId, "Nonmember" }, CancellationToken.None);
                usersAtLimit.Contains(countedUserId).Should().Be(expectedAtLimit);
                usersAtLimit.Should().NotContain("Nonmember");
                (await repository.GetUserIdsAtProjectLimitAsync(Array.Empty<string>(), CancellationToken.None))
                    .Should().BeEmpty();

                count.Should().Be(1);
                counts.Should().ContainSingle()
                    .Which.Should().Be(new KeyValuePair<string, int>(countedUserId, 1));
            }
        }

        [Fact]
        public async Task GetUserIdsNotCurrentlyActiveMembersAsync_ShouldReturnNewAndInactiveMemberIds()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Active-User");
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                db.Projects.Add(project);
                await db.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetUserIdsNotCurrentlyActiveMembersAsync(
                    projectId,
                    new[] { "Active-User", "Former-User", "New-User", "New-User", " " },
                    CancellationToken.None);

                result.Should().BeEquivalentTo(new[] { "Former-User", "New-User" });
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        public async Task AddMemberIfWithinProjectLimitAsync_ShouldEnforceLimitAcrossConcurrentAdds(int configuredLimit)
        {
            const string userId = "Limit-Race-User";
            var targetProjectIds = new List<Guid>();

            await using (var db = CreateKanbanDbContext())
            {
                for (var i = 0; i < configuredLimit - 1; i++)
                {
                    var project = new Project($"Existing Project {i}", "Description", $"Existing-Owner-{i}");
                    project.AddMember(userId);
                    db.Projects.Add(project);
                }

                var targetProject1 = new Project("Target Project 1", "Description", "Target-Owner-1");
                var targetProject2 = new Project("Target Project 2", "Description", "Target-Owner-2");
                db.Projects.AddRange(targetProject1, targetProject2);

                await db.SaveChangesAsync();

                targetProjectIds.Add(targetProject1.Id);
                targetProjectIds.Add(targetProject2.Id);
            }

            await using (var appDb = CreateAppDbContext())
            {
                appDb.Users.Add(CreateUser(userId));
                await appDb.SaveChangesAsync();
            }

            await using var db1 = CreateKanbanDbContext();
            await using var db2 = CreateKanbanDbContext();
            await using var appDb1 = CreateAppDbContext();
            await using var appDb2 = CreateAppDbContext();

            var project1 = await db1.Projects
                .Include(p => p.Members)
                .SingleAsync(p => p.Id == targetProjectIds[0]);

            var project2 = await db2.Projects
                .Include(p => p.Members)
                .SingleAsync(p => p.Id == targetProjectIds[1]);

            var repository1 = new ProjectMemberRepository(db1, appDb1, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));
            var repository2 = new ProjectMemberRepository(db2, appDb2, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));

            var results = await Task.WhenAll(
                repository1.AddMemberIfWithinProjectLimitAsync(project1, userId, CancellationToken.None),
                repository2.AddMemberIfWithinProjectLimitAsync(project2, userId, CancellationToken.None));

            results.Should().ContainSingle(x => x);
            results.Should().ContainSingle(x => !x);

            await using var verifyDb = CreateKanbanDbContext();
            await using var verifyAppDb = CreateAppDbContext();
            var verifyRepository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));

            var finalCount = await verifyRepository.GetJoinedProjectCountsAsync(userId, CancellationToken.None);
            finalCount.Should().Be(configuredLimit);
        }

        [Fact]
        public async Task AddMemberIfWithinProjectLimitAsync_ShouldHandleConcurrentFirstGuardCreation()
        {
            const string userId = "New-Guard-Race-User";
            var targetProjectIds = new List<Guid>();

            await using (var db = CreateKanbanDbContext())
            {
                var targetProject1 = new Project("First Guard Target 1", "Description", "First-Guard-Owner-1");
                var targetProject2 = new Project("First Guard Target 2", "Description", "First-Guard-Owner-2");
                db.Projects.AddRange(targetProject1, targetProject2);

                await db.SaveChangesAsync();

                targetProjectIds.Add(targetProject1.Id);
                targetProjectIds.Add(targetProject2.Id);
            }

            await using (var appDb = CreateAppDbContext())
            {
                appDb.Users.Add(CreateUser(userId));
                await appDb.SaveChangesAsync();
            }

            await using var db1 = CreateKanbanDbContext();
            await using var db2 = CreateKanbanDbContext();
            await using var appDb1 = CreateAppDbContext();
            await using var appDb2 = CreateAppDbContext();

            var project1 = await db1.Projects
                .Include(p => p.Members)
                .SingleAsync(p => p.Id == targetProjectIds[0]);

            var project2 = await db2.Projects
                .Include(p => p.Members)
                .SingleAsync(p => p.Id == targetProjectIds[1]);

            var repository1 = new ProjectMemberRepository(db1, appDb1, Options.Create(new ProjectOptions { MaxMembershipsPerUser = 1 }));
            var repository2 = new ProjectMemberRepository(db2, appDb2, Options.Create(new ProjectOptions { MaxMembershipsPerUser = 1 }));

            var results = await Task.WhenAll(
                repository1.AddMemberIfWithinProjectLimitAsync(project1, userId, CancellationToken.None),
                repository2.AddMemberIfWithinProjectLimitAsync(project2, userId, CancellationToken.None));

            results.Should().ContainSingle(x => x);
            results.Should().ContainSingle(x => !x);

            await using var verifyDb = CreateKanbanDbContext();
            await using var verifyAppDb = CreateAppDbContext();
            var verifyRepository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions { MaxMembershipsPerUser = 1 }));

            var finalCount = await verifyRepository.GetJoinedProjectCountsAsync(userId, CancellationToken.None);
            finalCount.Should().Be(1);

            var guardCount = await verifyDb.ProjectMembershipLimitGuards
                .CountAsync(x => x.UserId == userId);
            guardCount.Should().Be(1);
        }

        [Fact]
        public async Task AddMemberIfWithinProjectLimitAsync_ShouldReturnConflict_WhenConcurrentAddAlreadyCreatedSameMembership()
        {
            const string userId = "Same-Project-Race-User";
            Guid targetProjectId;

            await using (var db = CreateKanbanDbContext())
            {
                for (var i = 0; i < Constants.MaxProjects - 1; i++)
                {
                    var project = new Project($"Same Membership Existing Project {i}", "Description", $"Same-Membership-Owner-{i}");
                    project.AddMember(userId);
                    db.Projects.Add(project);
                }

                var targetProject = new Project("Same Membership Target", "Description", "Same-Membership-Target-Owner");
                db.Projects.Add(targetProject);

                await db.SaveChangesAsync();

                targetProjectId = targetProject.Id;
            }

            await using (var appDb = CreateAppDbContext())
            {
                appDb.Users.Add(CreateUser(userId));
                await appDb.SaveChangesAsync();
            }

            await using var db1 = CreateKanbanDbContext();
            await using var db2 = CreateKanbanDbContext();
            await using var appDb1 = CreateAppDbContext();
            await using var appDb2 = CreateAppDbContext();

            var project1 = await db1.Projects
                .Include(p => p.Members)
                .SingleAsync(p => p.Id == targetProjectId);

            var project2 = await db2.Projects
                .Include(p => p.Members)
                .SingleAsync(p => p.Id == targetProjectId);

            var repository1 = new ProjectMemberRepository(db1, appDb1, Options.Create(new ProjectOptions()));
            var repository2 = new ProjectMemberRepository(db2, appDb2, Options.Create(new ProjectOptions()));

            var task1 = CaptureConcurrentAddResult(repository1, project1, userId);
            var task2 = CaptureConcurrentAddResult(repository2, project2, userId);

            var results = await Task.WhenAll(task1, task2);

            results.Should().ContainSingle(x => x == ConcurrentAddResult.Added);
            results.Should().ContainSingle(x => x == ConcurrentAddResult.AlreadyMember);
            results.Should().NotContain(ConcurrentAddResult.ProjectLimitReached);
        }

        [Fact]
        public async Task AddMemberIfWithinProjectLimitAsync_ShouldReloadProject_WhenPreviousBulkOperationDetachedIt()
        {
            const string firstMemberId = "Detached-Bulk-First-User";
            const string secondMemberId = "Detached-Bulk-Second-User";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project(
                    "Detached Bulk Project",
                    "Description",
                    "Detached-Bulk-Owner");
                kanbanDb.Projects.Add(project);
                appDb.Users.AddRange(
                    CreateUser(firstMemberId),
                    CreateUser(secondMemberId));
                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = await kanbanDb.Projects
                    .Include(currentProject => currentProject.Members)
                    .SingleAsync(currentProject => currentProject.Id == projectId);
                var repository = new ProjectMemberRepository(kanbanDb, appDb, Options.Create(new ProjectOptions()));

                (await repository.AddMemberIfWithinProjectLimitAsync(
                    project,
                    firstMemberId,
                    CancellationToken.None)).Should().BeTrue();

                kanbanDb.ChangeTracker.Clear();
                kanbanDb.Entry(project).State.Should().Be(EntityState.Detached);

                (await repository.AddMemberIfWithinProjectLimitAsync(
                    project,
                    secondMemberId,
                    CancellationToken.None)).Should().BeTrue();
            }

            await using var verifyDb = CreateKanbanDbContext();
            var persistedMemberIds = await verifyDb.ProjectMembers
                .Where(member =>
                    member.ProjectId == projectId &&
                    member.IsActive &&
                    (member.UserId == firstMemberId || member.UserId == secondMemberId))
                .Select(member => member.UserId)
                .ToListAsync();
            persistedMemberIds.Should().BeEquivalentTo(firstMemberId, secondMemberId);
        }

        [Fact]
        public async Task AddMemberIfWithinProjectLimitAsync_ShouldRejectInactiveUserInsideTransaction()
        {
            const string inactiveUserId = "Inactive-Membership-Target";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project(
                    "Inactive Target Project",
                    "Description",
                    "Inactive-Target-Owner");
                var inactiveUser = CreateUser(inactiveUserId);
                inactiveUser.Deactivate();
                kanbanDb.Projects.Add(project);
                appDb.Users.Add(inactiveUser);
                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = await kanbanDb.Projects
                    .Include(currentProject => currentProject.Members)
                    .SingleAsync(currentProject => currentProject.Id == projectId);
                var repository = new ProjectMemberRepository(kanbanDb, appDb, Options.Create(new ProjectOptions()));

                var addMember = () => repository.AddMemberIfWithinProjectLimitAsync(
                    project,
                    inactiveUserId,
                    CancellationToken.None);

                await addMember.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("Target user is inactive.");
            }

            await using var verifyDb = CreateKanbanDbContext();
            (await verifyDb.ProjectMembers.AnyAsync(member =>
                member.ProjectId == projectId &&
                member.UserId == inactiveUserId &&
                member.IsActive)).Should().BeFalse();
        }

        [Fact]
        public async Task GetProjectMembersAsync_ShouldReturnOnlyActiveMembers()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Active-User");
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Active-User"),
                    CreateUser("Former-User"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetProjectMembersForActiveMemberAsync(
                    projectId,
                    1,
                    10,
                    null,
                    null,
                    CancellationToken.None);

                result.TotalCount.Should().Be(2);
                result.Items.Select(x => x.UserId).Should().BeEquivalentTo(new[] { "Owner-User", "Active-User" });
                result.Items.Should().OnlyContain(x => x.IsActive);
                result.Items.Should().Contain(x => x.UserId == "Owner-User" && x.ProjectRole == "Owner");
                result.Items.Should().Contain(x => x.UserId == "Active-User" && x.ProjectRole == "Member");
                result.Items.Should().OnlyContain(x => x.LeftAt == null);
            }
        }

        [Fact]
        public async Task GetProjectMembersAsync_ShouldIncludeInactiveMembers_WhenRequested()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Active-User");
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Active-User"),
                    CreateUser("Former-User"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetProjectMembersForOwnerAsync(
                    projectId,
                    1,
                    10,
                    null,
                    null,
                    CancellationToken.None);

                result.TotalCount.Should().Be(3);
                result.Items.Select(x => x.UserId).Should().BeEquivalentTo(new[] { "Owner-User", "Active-User", "Former-User" });
                result.Items.Should().Contain(x => !x.IsActive && x.UserId == "Former-User");
                result.Items.Should().Contain(x => x.UserId == "Former-User" && x.LeftAt != null);
            }
        }

        [Fact]
        public async Task GetOwnerTransferCandidatesAsync_ShouldFilterEligibilityBeforePagingAndCounting()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Active-User");
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Active-User"),
                    CreateUser("Former-User"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var activeCandidates = await repository.GetOwnerTransferCandidatesAsync(
                    projectId,
                    1,
                    1,
                    true,
                    null,
                    CancellationToken.None);

                activeCandidates.TotalCount.Should().Be(1);
                activeCandidates.TotalPages.Should().Be(1);
                activeCandidates.Items.Should().ContainSingle(x => x.UserId == "Active-User");

                var allCandidates = await repository.GetOwnerTransferCandidatesAsync(
                    projectId,
                    1,
                    10,
                    null,
                    null,
                    CancellationToken.None);

                allCandidates.TotalCount.Should().Be(2);
                allCandidates.Items.Select(x => x.UserId)
                    .Should().BeEquivalentTo(new[] { "Active-User", "Former-User" });
                allCandidates.Items.Should().NotContain(x => x.UserId == "Owner-User");
                allCandidates.Items.Should().OnlyContain(x => x.ProjectRole != "Owner");
            }
        }

        [Fact]
        public async Task GetOwnerTransferCandidatesAsync_ShouldApplySearchBeforePagingAndCounting()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Needle-User");
                project.AddMember("Later-User-1");
                project.AddMember("Later-User-2");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Needle-User", displayName: "Needle Candidate"),
                    CreateUser("Later-User-1", displayName: "Later Candidate One"),
                    CreateUser("Later-User-2", displayName: "Later Candidate Two"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetOwnerTransferCandidatesAsync(
                    projectId,
                    1,
                    1,
                    true,
                    "needle",
                    CancellationToken.None);

                result.TotalCount.Should().Be(1);
                result.TotalPages.Should().Be(1);
                result.Items.Should().ContainSingle(x => x.UserId == "Needle-User");
            }
        }

        [Fact]
        public async Task GetOwnerTransferCandidatesAsync_ShouldExcludeInactiveIdentityUsersBeforePagingAndCounting()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Inactive-User");
                project.AddMember("Active-User");
                project.Deactivate();

                kanbanDb.Projects.Add(project);

                var inactiveUser = CreateUser("Inactive-User", displayName: "Inactive Candidate");
                inactiveUser.Deactivate();

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    inactiveUser,
                    CreateUser("Active-User", displayName: "Active Candidate"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetOwnerTransferCandidatesAsync(
                    projectId,
                    1,
                    1,
                    null,
                    null,
                    CancellationToken.None);

                result.TotalCount.Should().Be(1);
                result.TotalPages.Should().Be(1);
                result.Items.Should().ContainSingle(x => x.UserId == "Active-User");
                result.Items.Should().NotContain(x => x.UserId == "Inactive-User");
            }
        }

        [Fact]
        public async Task GetProjectMembersAsync_ShouldFilterMembersBySearch()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Active-User");
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Active-User"),
                    CreateUser("Former-User"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetProjectMembersForOwnerAsync(
                    projectId,
                    1,
                    10,
                    null,
                    "former",
                    CancellationToken.None);

                result.TotalCount.Should().Be(1);
                result.Items.Should().ContainSingle(x => x.UserId == "Former-User");
            }
        }

        [Fact]
        public async Task GetProjectMembersAsync_ShouldSearchDisplayNameWithUnicodeCasing()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Elodie-User");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Elodie-User", displayName: "Élodie User"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetProjectMembersForOwnerAsync(
                    projectId,
                    1,
                    10,
                    null,
                    "élodie",
                    CancellationToken.None);

                result.TotalCount.Should().Be(1);
                result.Items.Should().ContainSingle(x => x.UserId == "Elodie-User");
            }
        }

        [Fact]
        public async Task GetProjectMembersAsync_ShouldFilterStatusAndIdentitySearchTogether()
        {
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Project", "Description", "Owner-User");
                project.AddMember("Active-User");
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");
                project.AddMember("Dormant-User");
                project.RemoveMember("Dormant-User");

                kanbanDb.Projects.Add(project);

                appDb.Users.AddRange(
                    CreateUser("Owner-User"),
                    CreateUser("Active-User"),
                    CreateUser("Former-User", userName: "active-former"),
                    CreateUser("Dormant-User"));

                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var result = await repository.GetProjectMembersForOwnerAsync(
                    projectId,
                    1,
                    10,
                    false,
                    "active",
                    CancellationToken.None);

                result.TotalCount.Should().Be(1);
                result.Items.Should().Contain(x => !x.IsActive && x.UserId == "Former-User");
                result.Items.Select(x => x.UserId).Should().NotContain("Dormant-User");
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        public async Task TransferOwnershipWithDemotedOwnerLimitAsync_ShouldDeactivatePreviousOwner_WhenAtProjectLimit(int configuredLimit)
        {
            const string ownerId = "Transfer-Limit-Owner";
            const string newOwnerId = "Transfer-New-Owner";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Transfer Project", "Description", ownerId);
                project.AddMember(newOwnerId);
                kanbanDb.Projects.Add(project);

                for (var i = 0; i < configuredLimit; i++)
                {
                    var joinedProject = new Project($"Joined Project {i}", "Description", $"Other-Owner-{i}");
                    joinedProject.AddMember(ownerId);
                    kanbanDb.Projects.Add(joinedProject);
                }

                await kanbanDb.SaveChangesAsync();
                appDb.Users.Add(CreateUser(newOwnerId));
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var project = await verifyDb.Projects
                    .Include(p => p.Members)
                    .SingleAsync(p => p.Id == projectId);
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));

                await repository.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    newOwnerId,
                    transferAsAdmin: false,
                    CancellationToken.None);

                var previousOwner = project.Members.Single(m => m.UserId == ownerId);
                var newOwner = project.Members.Single(m => m.UserId == newOwnerId);

                project.OwnerUserId.Should().Be(newOwnerId);
                previousOwner.ProjectRole.Should().Be("Member");
                previousOwner.IsActive.Should().BeFalse();
                previousOwner.LeftAt.Should().NotBeNull();
                newOwner.ProjectRole.Should().Be("Owner");
                newOwner.IsActive.Should().BeTrue();
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        public async Task TransferOwnershipWithDemotedOwnerLimitAsync_ShouldKeepPreviousOwnerActive_WhenDemotionReachesProjectLimit(int configuredLimit)
        {
            const string ownerId = "Transfer-Limit-Boundary-Owner";
            const string newOwnerId = "Transfer-Boundary-New-Owner";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Transfer Boundary Project", "Description", ownerId);
                project.AddMember(newOwnerId);
                kanbanDb.Projects.Add(project);

                for (var i = 0; i < configuredLimit - 1; i++)
                {
                    var joinedProject = new Project($"Boundary Joined Project {i}", "Description", $"Boundary-Owner-{i}");
                    joinedProject.AddMember(ownerId);
                    kanbanDb.Projects.Add(joinedProject);
                }

                await kanbanDb.SaveChangesAsync();
                appDb.Users.Add(CreateUser(newOwnerId));
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var project = await verifyDb.Projects
                    .Include(p => p.Members)
                    .SingleAsync(p => p.Id == projectId);
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));

                await repository.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    newOwnerId,
                    transferAsAdmin: false,
                    CancellationToken.None);

                var previousOwner = project.Members.Single(m => m.UserId == ownerId);
                var activeProjectCount = await repository.GetJoinedProjectCountsAsync(ownerId, CancellationToken.None);

                project.OwnerUserId.Should().Be(newOwnerId);
                previousOwner.ProjectRole.Should().Be("Member");
                previousOwner.IsActive.Should().BeTrue();
                previousOwner.LeftAt.Should().BeNull();
                activeProjectCount.Should().Be(configuredLimit);
            }
        }

        [Fact]
        public async Task TransferOwnershipWithDemotedOwnerLimitAsync_ShouldAddNewOwner_WhenAdminTargetIsNotMember()
        {
            const string ownerId = "Admin-Transfer-Owner";
            const string newOwnerId = "Admin-New-Owner";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Admin Transfer Project", "Description", ownerId);
                kanbanDb.Projects.Add(project);

                await kanbanDb.SaveChangesAsync();
                appDb.Users.Add(CreateUser(newOwnerId));
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var project = await verifyDb.Projects
                    .Include(p => p.Members)
                    .SingleAsync(p => p.Id == projectId);
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                await repository.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    newOwnerId,
                    transferAsAdmin: true,
                    CancellationToken.None);

                var previousOwner = project.Members.Single(m => m.UserId == ownerId);
                var newOwner = project.Members.Single(m => m.UserId == newOwnerId);

                project.OwnerUserId.Should().Be(newOwnerId);
                previousOwner.ProjectRole.Should().Be("Member");
                previousOwner.IsActive.Should().BeTrue();
                newOwner.ProjectRole.Should().Be("Owner");
                newOwner.IsActive.Should().BeTrue();
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var persistedProject = await verifyDb.Projects
                    .Include(p => p.Members)
                    .SingleAsync(p => p.Id == projectId);

                persistedProject.OwnerUserId.Should().Be(newOwnerId);
                persistedProject.Members.Should().ContainSingle(m => m.UserId == newOwnerId);
            }
        }

        [Fact]
        public async Task TransferOwnershipWithDemotedOwnerLimitAsync_ShouldRejectTargetDeactivatedBeforeTransactionalRecheck()
        {
            const string ownerId = "Transactional-Recheck-Owner";
            const string newOwnerId = "Transactional-Recheck-Target";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project("Transactional Recheck Project", "Description", ownerId);
                project.AddMember(newOwnerId);
                var target = CreateUser(newOwnerId);
                target.Deactivate();

                kanbanDb.Projects.Add(project);
                appDb.Users.Add(target);
                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var project = await verifyDb.Projects
                    .Include(p => p.Members)
                    .SingleAsync(p => p.Id == projectId);
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions()));

                var act = () => repository.TransferOwnershipWithDemotedOwnerLimitAsync(
                    project,
                    newOwnerId,
                    transferAsAdmin: false,
                    CancellationToken.None);

                await act.Should().ThrowAsync<InvalidOperationException>()
                    .WithMessage("Target user is inactive.");
                project.OwnerUserId.Should().Be(ownerId);
                project.Members.Single(member => member.UserId == ownerId)
                    .ProjectRole.Should().Be("Owner");
            }
        }

        [Fact]
        public async Task TransferOwnershipWithDemotedOwnerLimitAsync_ShouldCreateGuardForReloadedOwner()
        {
            const string originalOwnerId = "Reloaded-Guard-Original-Owner";
            const string currentOwnerId = "Reloaded-Guard-Current-Owner";
            const string finalOwnerId = "Reloaded-Guard-Final-Owner";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            await using (var appDb = CreateAppDbContext())
            {
                var project = new Project(
                    "Reloaded Owner Guard Project",
                    "Description",
                    originalOwnerId);
                project.AddMember(currentOwnerId);
                project.AddMember(finalOwnerId);
                kanbanDb.Projects.Add(project);
                appDb.Users.Add(CreateUser(finalOwnerId));
                await kanbanDb.SaveChangesAsync();
                await appDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using var operationDb = CreateKanbanDbContext();
            await using var operationAppDb = CreateAppDbContext();
            var staleProject = await operationDb.Projects
                .Include(project => project.Members)
                .SingleAsync(project => project.Id == projectId);

            await using (var concurrentDb = CreateKanbanDbContext())
            {
                var currentProject = await concurrentDb.Projects
                    .Include(project => project.Members)
                    .SingleAsync(project => project.Id == projectId);
                currentProject.TransferOwnershipAsAdmin(
                    currentOwnerId,
                    deactivateDemotedOwners: false);
                await concurrentDb.SaveChangesAsync();
            }

            operationDb.ChangeTracker.Clear();
            var repository = new ProjectMemberRepository(operationDb, operationAppDb, Options.Create(new ProjectOptions()));

            await repository.TransferOwnershipWithDemotedOwnerLimitAsync(
                staleProject,
                finalOwnerId,
                transferAsAdmin: false,
                CancellationToken.None);

            var persistedProject = await operationDb.Projects
                .AsNoTracking()
                .SingleAsync(project => project.Id == projectId);
            persistedProject.OwnerUserId.Should().Be(finalOwnerId);
            (await operationDb.ProjectMembershipLimitGuards
                .AnyAsync(guard => guard.UserId == currentOwnerId)).Should().BeTrue();
        }

        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        public async Task ReactivateProjectWithMemberLimitAsync_ShouldDeactivateActiveNonOwner_WhenActivationWouldExceedProjectLimit(int configuredLimit)
        {
            const string ownerId = "Reactivation-Owner";
            const string memberId = "Reactivation-Limit-Member";
            Guid projectId;

            await using (var kanbanDb = CreateKanbanDbContext())
            {
                var project = new Project("Reactivation Project", "Description", ownerId);
                project.AddMember(memberId);
                project.Deactivate();
                project.RejoinMember(memberId);
                kanbanDb.Projects.Add(project);

                for (var i = 0; i < configuredLimit; i++)
                {
                    var joinedProject = new Project($"Existing Active Project {i}", "Description", $"Existing-Owner-{i}");
                    joinedProject.AddMember(memberId);
                    kanbanDb.Projects.Add(joinedProject);
                }

                await kanbanDb.SaveChangesAsync();
                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            await using (var verifyAppDb = CreateAppDbContext())
            {
                var project = await verifyDb.Projects
                    .Include(p => p.Members)
                    .SingleAsync(p => p.Id == projectId);
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb, Options.Create(new ProjectOptions { MaxMembershipsPerUser = configuredLimit }));

                await repository.ReactivateProjectWithMemberLimitAsync(
                    project,
                    CancellationToken.None);

                var member = project.Members.Single(m => m.UserId == memberId);

                project.IsActive.Should().BeTrue();
                member.ProjectRole.Should().Be("Member");
                member.IsActive.Should().BeFalse();
                member.LeftAt.Should().NotBeNull();
            }
        }

        private static Infrastructure.Identity.ApplicationUser CreateUser(string userId, string? userName = null, string? displayName = null)
        {
            var resolvedUserName = userName ?? userId;

            var user = new Infrastructure.Identity.ApplicationUser
            {
                Id = userId,
                UserName = resolvedUserName,
                NormalizedUserName = resolvedUserName.ToUpperInvariant(),
                Email = $"{userId}@test.com",
                NormalizedEmail = $"{userId}@test.com".ToUpperInvariant(),
                EmailConfirmed = true
            };

            user.SetDisplayName(displayName ?? resolvedUserName);

            return user;
        }

        private static async Task<ConcurrentAddResult> CaptureConcurrentAddResult(
            ProjectMemberRepository repository,
            Project project,
            string userId)
        {
            try
            {
                var added = await repository.AddMemberIfWithinProjectLimitAsync(
                    project,
                    userId,
                    CancellationToken.None);

                return added
                    ? ConcurrentAddResult.Added
                    : ConcurrentAddResult.ProjectLimitReached;
            }
            catch (ConflictException)
            {
                return ConcurrentAddResult.AlreadyMember;
            }
        }

        private enum ConcurrentAddResult
        {
            Added,
            AlreadyMember,
            ProjectLimitReached
        }
    }
}
