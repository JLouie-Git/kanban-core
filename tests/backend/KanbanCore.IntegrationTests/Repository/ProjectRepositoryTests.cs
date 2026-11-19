using System.Data.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KanbanCore.IntegrationTests.Repository
{
    public sealed class ProjectRepositoryTests : IntegrationTestBase
    {
        private readonly string _userId = "User-123";
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";
        private readonly List<AppDbContext> _appDbContexts = [];

        public ProjectRepositoryTests(PostgresContainerFixture postgres) : base(postgres) { }

        private ProjectRepository CreateRepository(KanbanDbContext dbContext)
        {
            var appDbContext = CreateAppDbContext();
            _appDbContexts.Add(appDbContext);

            return new ProjectRepository(dbContext, appDbContext);
        }

        public override async Task DisposeAsync()
        {
            foreach (var appDbContext in _appDbContexts)
            {
                await appDbContext.DisposeAsync();
            }

            await base.DisposeAsync();
        }

        [Fact]
        public async Task AddAsync_Should_InsertProject()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var repository = CreateRepository(db);
                var project = new Project(_projectName, _projectDescription, _userId);

                await repository.AddAsync(project, CancellationToken.None);
                await repository.SaveChangesAsync(CancellationToken.None);

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var loaded = await verifyDb.Projects.FindAsync(projectId);

                loaded.Should().NotBeNull();
                loaded.OwnerUserId.Should().Be(_userId);
                loaded.Name.Should().Be(_projectName);
                loaded.Description.Should().Be(_projectDescription);
            }
        }

        [Fact]
        public async Task ProjectNameExistsForOwnerAsync_Should_ReturnTrue_WhenNameExistsForOwner() 
        {
            await using (var db = CreateKanbanDbContext())
            {
                db.Projects.Add(new Project(_projectName, _projectDescription, _userId));
                await db.SaveChangesAsync();
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);
                var exists = await repository.ProjectNameExistsForOwnerAsync(_userId, _projectName, CancellationToken.None);
            
                exists.Should().BeTrue();
            }
        }

        [Fact]

        public async Task ProjectNameExistsForOwnerAsync_Should_ReturnFalse_WhenNameExistForDifferentOwner()
        {
            await using (var db = CreateKanbanDbContext())
            {
                db.Projects.Add(new Project(_projectName, _projectDescription, _userId));
                await db.SaveChangesAsync();
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);
                var exists = await repository.ProjectNameExistsForOwnerAsync("Other-User", _projectName, CancellationToken.None);

                exists.Should().BeFalse();
            }
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_Should_ReturnOwnedOrMemberProjects()
        {
            Guid excludedProjectId;

            await using (var db = CreateKanbanDbContext())
            {
                var p1 = new Project("Project 1", "Description 1", _userId);
                var p2 = new Project("Project 2", "Description 2", "Other-User");
                p2.AddMember(_userId);

                var p3 = new Project("Project 3", "Description 3", "Other-User");

                db.Projects.Add(p1);
                db.Projects.Add(p2);
                db.Projects.Add(p3);

                await db.SaveChangesAsync();

                excludedProjectId = p3.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var projectList = await repository.GetMyProjectOverviewsAsync(_userId, 1, 20, false, null, null, CancellationToken.None);

                projectList.Should().NotBeNull();
                projectList.Items.Should().HaveCount(2);
                projectList.Items.Should().NotContain(x => x.Id == excludedProjectId);
                projectList.TotalCount.Should().Be(2);
            }
        }

        [Fact]
        public async Task GetMyProjectOverviewsAsync_Should_Include_Project_ForInactiveFormerMember()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var project = new Project(_projectName, _projectDescription, _userId);
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                db.Projects.Add(project);
                await db.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var projectList = await repository.GetMyProjectOverviewsAsync("Former-User", 1, 20, false, null, null, CancellationToken.None);

                projectList.Items.Should().ContainSingle(x => x.Id == projectId);
                projectList.TotalCount.Should().Be(1);
            }
        }

        [Fact]
        public async Task GetMyProjectOverviewsAsync_ShouldKeepCountAndItemsConsistentDuringOwnershipTransfer()
        {
            const string newOwnerId = "New-Owner";
            var project = new Project(_projectName, _projectDescription, _userId);
            project.AddMember(newOwnerId);

            await using var writer = CreateKanbanDbContext();
            writer.Projects.Add(project);
            await writer.SaveChangesAsync();

            var interceptor = new AfterFirstRead(async ct =>
            {
                project.TransferOwnership(newOwnerId);
                await writer.SaveChangesAsync(ct);
            });
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseNpgsql(ConnectionString)
                .AddInterceptors(interceptor)
                .Options;
            await using var reader = new KanbanDbContext(options);
            var repository = CreateRepository(reader);

            var beforeTransfer = await repository.GetMyProjectOverviewsAsync(
                _userId, 1, 1, ownedByMe: true, null, null, CancellationToken.None);
            beforeTransfer.TotalCount.Should().Be(1);
            beforeTransfer.TotalPages.Should().Be(1);
            beforeTransfer.Items.Should().ContainSingle(item => item.Id == project.Id);

            var afterTransfer = await repository.GetMyProjectOverviewsAsync(
                _userId, 1, 1, ownedByMe: true, null, null, CancellationToken.None);
            afterTransfer.TotalCount.Should().Be(0);
            afterTransfer.TotalPages.Should().Be(0);
            afterTransfer.Items.Should().BeEmpty();
        }

        [Fact]
        public async Task GetByIdForUserReadOnlyAsync_Should_ReturnProjectOwned()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var p = new Project(_projectName, _projectDescription, _userId);

                db.Projects.Add(p);

                await db.SaveChangesAsync();

                projectId = p.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var loaded = await repository.GetProjectOverviewForUserAsync(projectId, _userId, CancellationToken.None);
                loaded.Should().NotBeNull();
                loaded.Name.Should().Be(_projectName);
                loaded.Description.Should().Be(_projectDescription);
            }
        }

        [Fact]
        public async Task GetByIdForUserReadOnlyAsync_Should_ReturnProjectAsMember()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var p = new Project(_projectName, _projectDescription, _userId);
                p.AddMember("Other-User");
                db.Projects.Add(p);

                await db.SaveChangesAsync();

                projectId = p.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var loaded = await repository.GetProjectOverviewForUserAsync(projectId, "Other-User", CancellationToken.None);
                loaded.Should().NotBeNull();
                loaded.Name.Should().Be(_projectName);
                loaded.Description.Should().Be(_projectDescription);
                loaded.OwnerUserId.Should().Be(_userId);
            }
        }

        [Fact]
        public async Task GetProjectOverviewForUserAsync_Should_ReturnProject_ForInactiveFormerMember()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var project = new Project(_projectName, _projectDescription, _userId);
                project.AddMember("Former-User");
                project.RemoveMember("Former-User");

                db.Projects.Add(project);
                await db.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var loaded = await repository.GetProjectOverviewForUserAsync(projectId, "Former-User", CancellationToken.None);

                loaded.Should().NotBeNull();
                loaded!.Id.Should().Be(projectId);
            }
        }

        [Fact]
        public async Task GetByIdForUserReadOnlyAsync_Should_ReturnNull_WhenNotOwnerOrMember()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var p = new Project(_projectName, _projectDescription, _userId);
                db.Projects.Add(p);

                await db.SaveChangesAsync();

                projectId = p.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var loaded = await repository.GetProjectOverviewForUserAsync(projectId, "Other-User", CancellationToken.None);
                loaded.Should().BeNull();
            }
        }

        [Fact]
        public async Task GetByIdForOwnedProjectAsync_Should_ReturnProjectOwned()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var p = new Project(_projectName, _projectDescription, _userId);

                db.Projects.Add(p);

                await db.SaveChangesAsync();

                projectId = p.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var loaded = await repository.GetByIdForOwnedProjectAsync(projectId, _userId, CancellationToken.None);
                loaded.Should().NotBeNull();
                loaded.Name.Should().Be(_projectName);
                loaded.Description.Should().Be(_projectDescription);
            }
        }

        [Fact]
        public async Task GetByIdForOwnedProjectAsync_Should_ReturnNull_WhenNotOwned()
        {
            Guid projectId;

            await using (var db = CreateKanbanDbContext())
            {
                var p = new Project(_projectName, _projectDescription, _userId);
                p.AddMember("Other-User");
                db.Projects.Add(p);

                await db.SaveChangesAsync();

                projectId = p.Id;
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);

                var loaded = await repository.GetByIdForOwnedProjectAsync(projectId, "Other-User", CancellationToken.None);
                loaded.Should().BeNull();
            }
        }

        [Fact]
        public async Task SaveChangesAsync_Should_Throw_Exception_WhenNameExistForOwner()
        {
            await using (var db = CreateKanbanDbContext())
            {
                db.Projects.Add(new Project(_projectName, _projectDescription, _userId));
                await db.SaveChangesAsync();
            }

            await using (var verifyDb = CreateKanbanDbContext())
            {
                var repository = CreateRepository(verifyDb);
                await repository.AddAsync(new Project(_projectName, "Other Description", _userId), CancellationToken.None);

                var act = async () => await repository.SaveChangesAsync(CancellationToken.None);

                await act.Should().ThrowAsync<ConflictException>()
                    .WithMessage("*already exists*");
            }
        }

        [Fact]
        public async Task SaveChangesAsync_Should_Throw_Exception_WhenVersionIsStale()
        {
            Guid projectId;

            await using (var seedDb = CreateKanbanDbContext())
            {
                var project = new Project(_projectName, _projectDescription, _userId);
                seedDb.Projects.Add(project);
                await seedDb.SaveChangesAsync();

                projectId = project.Id;
            }

            await using var db1 = CreateKanbanDbContext();
            await using var db2 = CreateKanbanDbContext();

            var repo1 = CreateRepository(db1);
            var repo2 = CreateRepository(db2);

            var project1 = await repo1.GetByIdForOwnedProjectAsync(projectId, _userId, CancellationToken.None);
            var project2 = await repo2.GetByIdForOwnedProjectAsync(projectId, _userId, CancellationToken.None);

            project1.Should().NotBeNull();
            project2.Should().NotBeNull();

            var staleVersion = project2.Version;

            project1.UpdateInfo("Updated in db1", _projectDescription, null, null);
            await repo1.SaveChangesAsync(CancellationToken.None);

            repo2.SetOriginalXmin(project2, staleVersion);
            project2.UpdateInfo("Updated in db2", _projectDescription, null, null);

            var act = async () => await repo2.SaveChangesAsync(CancellationToken.None);

            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("*modified by another user*");
        }

        private sealed class AfterFirstRead(Func<CancellationToken, Task> onRead) : DbCommandInterceptor
        {
            private bool _hasRun;

            public override async ValueTask<DbDataReader> ReaderExecutedAsync(
                DbCommand command,
                CommandExecutedEventData eventData,
                DbDataReader result,
                CancellationToken cancellationToken = default)
            {
                if (!_hasRun)
                {
                    _hasRun = true;
                    await onRead(cancellationToken);
                }

                return result;
            }
        }
    }
}
