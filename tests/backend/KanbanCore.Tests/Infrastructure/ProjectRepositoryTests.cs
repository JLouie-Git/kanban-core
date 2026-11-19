using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Tests.Common;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Tests.Infrastructure
{
    public class ProjectRepositoryTests : IDisposable
    {
        private readonly string _ownerId = "User-123";
        private readonly string _otherId = "Other-123";
        private readonly AppDbContext _appDbContext = NewAppInMemoryContext();

        private static DbContextOptions<KanbanDbContext> NewInMemoryOptions()
        {
            return new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase(databaseName: $"kanban-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        private static AppDbContext NewAppInMemoryContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName: $"app-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;

            return new AppDbContext(options);
        }

        public void Dispose()
        {
            _appDbContext.Dispose();
            GC.SuppressFinalize(this);
        }

        [Fact]
        public async Task AddAsync_AddNewProject()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project", "Description", _ownerId);

            var repo = new ProjectRepository(ctx, _appDbContext);
            await repo.AddAsync(p1, CancellationToken.None);
            await repo.SaveChangesAsync(CancellationToken.None);

            var result = await repo.GetByIdForOwnedProjectAsync(p1.Id, _ownerId, CancellationToken.None);

            result.Should().NotBeNull();
            result.Id.Should().Be(p1.Id);
            result.Name.Should().Be("Test Project");
            result.OwnerUserId.Should().Be(p1.OwnerUserId);
        }

        [Fact]
        public async Task ProjectNameExistsForOwnerAsync_ReturnsTrue_WhenNameExist()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            var p2 = new Project("Test Project 2", "Description 2", _otherId);

            ctx.Projects.Add(p1);
            ctx.Projects.Add(p2);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.ProjectNameExistsForOwnerAsync(_ownerId, "Test Project 1", CancellationToken.None);

            result.Should().BeTrue();
            p1.NormalizedName.Should().Be("TEST PROJECT 1");
        }

        [Fact]
        public async Task ProjectNameExistsForOwnerAsync_ReturnsFalse_WhenNameDoesNotExist()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project", "Description", _otherId);

            ctx.Projects.Add(p1);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.ProjectNameExistsForOwnerAsync(_ownerId, "Test Project", CancellationToken.None);

            result.Should().BeFalse();
        }

        [Fact]
        public async Task ProjectNameExistsForOwnerAsync_UsesNormalizedName()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Test Project", "Description", _ownerId);

            ctx.Projects.Add(project);
            await ctx.SaveChangesAsync();

            project.UpdateInfo("Release Project", "Description", null, null);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var oldNameResult = await repo.ProjectNameExistsForOwnerAsync(_ownerId, "test project", CancellationToken.None);
            var newNameResult = await repo.ProjectNameExistsForOwnerAsync(_ownerId, "release project", CancellationToken.None);

            oldNameResult.Should().BeFalse();
            newNameResult.Should().BeTrue();
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_GetProjectsOwnedOrMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            var p2 = new Project("Test Project 2", "Description 2", _ownerId);

            ctx.Projects.Add(p1);
            ctx.Projects.Add(p2);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetMyProjectOverviewsAsync(_ownerId, 1, 20, false, null, null, CancellationToken.None);

            result.Items.Should().HaveCount(2);
            result.Page.Should().Be(1);
            result.PageSize.Should().Be(20);
            result.TotalCount.Should().Be(2);
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_GetProjectsAsMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            p1.AddMember(_otherId);
            var p2 = new Project("Test Project 2", "Description 2", _ownerId);
            p2.AddMember(_otherId);

            ctx.Projects.Add(p1);
            ctx.Projects.Add(p2);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetMyProjectOverviewsAsync(_otherId, 1, 20, false, null, null, CancellationToken.None);

            result.Items.Should().HaveCount(2);
            result.TotalCount.Should().Be(2);
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_ShouldApplyPagination()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            var p2 = new Project("Test Project 2", "Description 2", _ownerId);
            var p3 = new Project("Test Project 3", "Description 3", _ownerId);

            ctx.Projects.AddRange(p1, p2, p3);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetMyProjectOverviewsAsync(_ownerId, 2, 1, false, null, null, CancellationToken.None);

            result.Items.Should().HaveCount(1);
            result.Page.Should().Be(2);
            result.PageSize.Should().Be(1);
            result.TotalCount.Should().Be(3);
            result.TotalPages.Should().Be(3);
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_ShouldOrderActiveProjectsFirstThenByLastUpdate()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var oldActiveProject = new Project("Old Active Project", "Description 1", _ownerId);
            var newestInactiveProject = new Project("Newest Inactive Project", "Description 2", _ownerId);
            var newestActiveProject = new Project("Newest Active Project", "Description 3", _ownerId);

            ctx.Projects.AddRange(oldActiveProject, newestInactiveProject, newestActiveProject);
            await ctx.SaveChangesAsync();

            await Task.Delay(10);
            newestInactiveProject.UpdateInfo(
                newestInactiveProject.Name,
                newestInactiveProject.Description,
                newestInactiveProject.StartDate,
                newestInactiveProject.EndDate);
            newestInactiveProject.Deactivate();
            await Task.Delay(10);
            newestActiveProject.UpdateInfo(
                newestActiveProject.Name,
                newestActiveProject.Description,
                newestActiveProject.StartDate,
                newestActiveProject.EndDate);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetMyProjectOverviewsAsync(_ownerId, 1, 20, false, null, null, CancellationToken.None);

            result.Items.Select(project => project.Id).Should().Equal(
                newestActiveProject.Id,
                oldActiveProject.Id,
                newestInactiveProject.Id);
        }

        [Fact]
        public async Task GetByIdForUserReadOnlyAsync_GetProjectOwnedOrMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);

            ctx.Projects.Add(p1);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetProjectOverviewForUserAsync(p1.Id, _ownerId, CancellationToken.None);

            result.Should().NotBeNull();
            result.Name.Should().Be(p1.Name);
            result.Description.Should().Be(p1.Description);
            result.OwnerUserId.Should().Be(p1.OwnerUserId);
        }

        [Fact]
        public async Task GetByIdForUserReadOnlyAsync_GetProjectAsMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            p1.AddMember(_otherId);

            ctx.Projects.Add(p1);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetProjectOverviewForUserAsync(p1.Id, _otherId, CancellationToken.None);

            result.Should().NotBeNull();
            result.Name.Should().Be(p1.Name);
            result.Description.Should().Be(p1.Description);
            result.OwnerUserId.Should().Be(p1.OwnerUserId);
        }

        [Fact]
        public async Task CanAccessProjectAsync_ShouldReturnTrue_ForOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Test Project", "Description", _ownerId);

            ctx.Projects.Add(project);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.CanAccessProjectAsync(project.Id, _ownerId, CancellationToken.None);

            result.Should().BeTrue();
        }

        [Fact]
        public async Task CanAccessProjectAsync_ShouldReturnTrue_ForActiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Test Project", "Description", _ownerId);
            project.AddMember(_otherId);

            ctx.Projects.Add(project);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.CanAccessProjectAsync(project.Id, _otherId, CancellationToken.None);

            result.Should().BeTrue();
        }

        [Fact]
        public async Task CanAccessProjectAsync_ShouldReturnFalse_ForInactiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Test Project", "Description", _ownerId);
            project.AddMember(_otherId);
            project.RemoveMember(_otherId);

            ctx.Projects.Add(project);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.CanAccessProjectAsync(project.Id, _otherId, CancellationToken.None);

            result.Should().BeFalse();
        }

        [Fact]
        public async Task GetByIdForOwnedProjectAsync_GetProjectOwned()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);

            ctx.Projects.Add(p1);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetByIdForOwnedProjectAsync(p1.Id, _ownerId, CancellationToken.None);

            result.Should().NotBeNull();
            result.Name.Should().Be(p1.Name);
            result.Description.Should().Be(p1.Description);
            result.OwnerUserId.Should().Be(p1.OwnerUserId);
        }

        [Fact]
        public async Task GetByIdForOwnedProjectAsync_GetProjectAsMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            p1.AddMember(_otherId);

            ctx.Projects.Add(p1);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);
            var result = await repo.GetByIdForOwnedProjectAsync(p1.Id, _otherId, CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public void SetOriginalXmin_SetOriginalValue_ForVersionProperty()
        {
            var options = NewInMemoryOptions();
            using var ctx = new KanbanDbContext(options);

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            ctx.Attach(p1);

            var repo = new ProjectRepository(ctx, _appDbContext);
            const uint expectedVersion = 123;

            repo.SetOriginalXmin(p1, expectedVersion);

            var original = ctx.Entry(p1).Property(p => p.Version).OriginalValue;
            original.Should().Be(expectedVersion);
        }

        [Fact]
        public async Task GetAllProjectsAsync_ShouldIncludeOwnerActiveStatus()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var owner = new ApplicationUser
            {
                Id = _ownerId,
                UserName = "owner",
                Email = "owner@test.com"
            };
            owner.SetDisplayName("Owner User");
            owner.Deactivate();

            var project = new Project("Test Project", "Description", _ownerId);

            _appDbContext.Users.Add(owner);
            ctx.Projects.Add(project);
            await _appDbContext.SaveChangesAsync();
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.GetAllProjectsAsync(null, null, null, 1, 10, CancellationToken.None);

            var item = result.Items.Should().ContainSingle().Subject;
            item.OwnerIsActive.Should().BeFalse();
            item.OwnerEmail.Should().Be("owner@test.com");
            item.OwnerDisplayName.Should().Be("Owner User");
        }

        [Fact]
        public async Task GetAllProjectsAsync_ShouldFilterBySearchAndStatus()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);
            var owner = new ApplicationUser
            {
                Id = _ownerId,
                UserName = "project-owner",
                Email = "owner@test.com"
            };
            owner.SetDisplayName("Project Owner");

            var activeProject = new Project("Launch Roadmap", "Public launch work", _ownerId);
            var inactiveProject = new Project("Archive Cleanup", "Old work", _ownerId);
            inactiveProject.Deactivate();
            var otherProject = new Project("Billing", "Finance work", _ownerId);

            _appDbContext.Users.Add(owner);
            ctx.Projects.AddRange(activeProject, inactiveProject, otherProject);
            await _appDbContext.SaveChangesAsync();
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.GetAllProjectsAsync("owner", true, null, 1, 10, CancellationToken.None);

            result.Items.Should().HaveCount(2);
            result.Items.Should().Contain(x => x.ProjectId == activeProject.Id);
            result.Items.Should().Contain(x => x.ProjectId == otherProject.Id);
            result.Items.Should().NotContain(x => x.ProjectId == inactiveProject.Id);
        }

        [Fact]
        public async Task GetAllProjectsAsync_ShouldSearchOwnerDisplayNameWithUnicodeCasing()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);
            var ownerId = "unicode-owner";
            var owner = new ApplicationUser
            {
                Id = ownerId,
                UserName = "elodie-owner",
                NormalizedUserName = "ELODIE-OWNER",
                Email = "elodie@test.com",
                NormalizedEmail = "ELODIE@TEST.COM"
            };
            owner.SetDisplayName("Élodie Owner");
            var project = new Project("Launch Roadmap", "Public launch work", ownerId);

            _appDbContext.Users.Add(owner);
            ctx.Projects.Add(project);
            await _appDbContext.SaveChangesAsync();
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.GetAllProjectsAsync("élodie", null, null, 1, 10, CancellationToken.None);

            result.Items.Should().ContainSingle(x => x.ProjectId == project.Id);
        }

        [Fact]
        public async Task GetAllProjectsAsync_ShouldFilterByExactOwnerId()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);
            var targetOwner = new ApplicationUser
            {
                Id = _ownerId,
                UserName = "target-owner",
                Email = "target@test.com"
            };
            targetOwner.SetDisplayName("Target Owner");
            var otherOwner = new ApplicationUser
            {
                Id = _otherId,
                UserName = "other-owner",
                Email = "other@test.com"
            };
            otherOwner.SetDisplayName("Other Owner");
            var targetProject = new Project("Target Project", "Description", _ownerId);
            var otherProject = new Project("Other Project", "Description", _otherId);

            _appDbContext.Users.AddRange(targetOwner, otherOwner);
            ctx.Projects.AddRange(targetProject, otherProject);
            await _appDbContext.SaveChangesAsync();
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.GetAllProjectsAsync(null, null, _ownerId, 1, 10, CancellationToken.None);

            result.Items.Should().ContainSingle(x => x.ProjectId == targetProject.Id);
            result.Items.Should().NotContain(x => x.ProjectId == otherProject.Id);
        }

        [Fact]
        public async Task GetProjectLookupAsync_ShouldReturnActiveProjectsMatchingSearch()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var activeProject = new Project("Launch Roadmap", "Description", _ownerId);
            var inactiveProject = new Project("Launch Archive", "Description", _ownerId);
            inactiveProject.Deactivate();
            var otherProject = new Project("Billing", "Description", _ownerId);

            ctx.Projects.AddRange(activeProject, inactiveProject, otherProject);
            await ctx.SaveChangesAsync();

            var repo = new ProjectRepository(ctx, _appDbContext);

            var result = await repo.GetProjectLookupAsync("launch", 1, 10, CancellationToken.None);

            result.Items.Should().ContainSingle();
            result.Items.Single().Should().BeEquivalentTo(new
            {
                Id = activeProject.Id,
                Name = "Launch Roadmap"
            });
            result.TotalCount.Should().Be(1);
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsConcurrencyExeption()
        {
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase($"concurrency-{Guid.NewGuid()}")
                .Options;

            using var ctx = new ConcurrencyThrowingKanbanDbContext(options);
            var repo = new ProjectRepository(ctx, _appDbContext);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("*modified by another user*");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateProjectNameExeption()
        {
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase($"concurrency-{Guid.NewGuid()}")
                .Options;

            using var ctx = new UniqueViolationThrowingKanbanDbContext(options);
            var repo = new ProjectRepository(ctx, _appDbContext);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateProjectNameException_ForCaseInsensitiveIndex()
        {
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase($"concurrency-{Guid.NewGuid()}")
                .Options;

            using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Projects_OwnerUserId_Name_CI");
            var repo = new ProjectRepository(ctx, _appDbContext);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Project name already exists.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateProjectNameException_ForNormalizedNameIndex()
        {
            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase($"concurrency-{Guid.NewGuid()}")
                .Options;

            using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Projects_OwnerUserId_NormalizedName");
            var repo = new ProjectRepository(ctx, _appDbContext);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Project name already exists.");
        }
    }
}
