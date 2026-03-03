using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Tests.Infrastructure
{
    public class ProjectRepositoryTests
    {
        private readonly string _ownerId = "User-123";
        private readonly string _otherId = "Other-123";

        private static KanbanDbContext CreateSqliteContext()
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();

            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA foreign_keys=ON;";
                cmd.ExecuteNonQuery();
            }

            var options = new DbContextOptionsBuilder<KanbanDbContext>()
                .UseSqlite(connection)
                .Options;

            var context = new KanbanDbContext(options);
            context.Database.EnsureCreated();

            return context;
        }

        [Fact]
        public async Task AddAsync_AddNewProject()
        {
            using var context = CreateSqliteContext();

            var p1 = new Project("Test Project", "Description", _ownerId);

            var repo = new ProjectRepository(context);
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
            using var context = CreateSqliteContext();

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            var p2 = new Project("Test Project 2", "Description 2", _otherId);

            context.Projects.Add(p1);
            context.Projects.Add(p2);
            await context.SaveChangesAsync();

            var repo = new ProjectRepository(context);
            var result = await repo.ProjectNameExistsForOwnerAsync(_ownerId, "Test Project 1", CancellationToken.None);

            result.Should().BeTrue();
        }

        [Fact]
        public async Task ProjectNameExistsForOwnerAsync_ReturnsFalse_WhenNameDoesNotExist()
        {
            using var context = CreateSqliteContext();

            var p1 = new Project("Test Project", "Description", _otherId);

            context.Projects.Add(p1);
            await context.SaveChangesAsync();

            var repo = new ProjectRepository(context);
            var result = await repo.ProjectNameExistsForOwnerAsync(_ownerId, "Test Project", CancellationToken.None);

            result.Should().BeFalse();
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_GetProjectsOwnedOrMember()
        {
            using var context = CreateSqliteContext();

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            var p2 = new Project("Test Project 2", "Description 2", _ownerId);

            context.Projects.Add(p1);
            context.Projects.Add(p2);
            await context.SaveChangesAsync();

            var repo = new ProjectRepository(context);
            var result = await repo.GetMyProjectReadOnlyAsync(_ownerId, CancellationToken.None);

            result.Should().HaveCount(2);
        }

        [Fact]
        public async Task GetMyProjectReadOnlyAsync_GetProjectsAsMember()
        {
            using var context = CreateSqliteContext();

            var p1 = new Project("Test Project 1", "Description 1", _ownerId);
            p1.AddMember(_otherId);
            var p2 = new Project("Test Project 2", "Description 2", _ownerId);
            p2.AddMember(_otherId);

            context.Projects.Add(p1);
            context.Projects.Add(p2);
            await context.SaveChangesAsync();

            var repo = new ProjectRepository(context);
            var result = await repo.GetMyProjectReadOnlyAsync(_otherId, CancellationToken.None);

            result.Should().HaveCount(2);
        }
    }
}
