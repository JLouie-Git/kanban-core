using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Repository
{
    public sealed class ProjectRepositoryTests : IntegrationTestBase
    {
        public ProjectRepositoryTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Fact]
        public async Task Should_InsertAndLoadProject()
        {
            const string ownerId = "User-123";
            await using var db = CreateDbContext();

            var project = new Project("Test Project", "Test Description", ownerId);
            db.Projects.Add(project);
            await db.SaveChangesAsync();

            var loaded = await db.Projects.FindAsync(project.Id);

            loaded.Should().NotBeNull();
            loaded.OwnerUserId.Should().Be(ownerId);
        }
    }
}
