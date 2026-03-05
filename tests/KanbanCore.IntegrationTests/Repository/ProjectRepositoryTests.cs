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
            Guid projectId;

            await using (var db = CreateDbContext())
            {
                var project = new Project("Test Project", "Test Description", ownerId);
                db.Projects.Add(project);
                await db.SaveChangesAsync();

                projectId = project.Id;
            }

            await using (var verifyDb = CreateDbContext())
            {
                var loaded = await verifyDb.Projects.FindAsync(projectId);

                loaded.Should().NotBeNull();
                loaded.OwnerUserId.Should().Be(ownerId);
            }
        }
    }
}
