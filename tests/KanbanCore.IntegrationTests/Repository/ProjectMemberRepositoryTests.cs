using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.IntegrationTests.Fixtures;

namespace KanbanCore.IntegrationTests.Repository
{
    public sealed class ProjectMemberRepositoryTests : IntegrationTestBase
    {
        public ProjectMemberRepositoryTests(PostgresContainerFixture postgres) : base(postgres) { }

        [Fact]
        public async Task GetJoinedProjectCountsAsync_ShouldCountOnlyActiveMemberships_OnActiveNonOwnedProjects()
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
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb);

                var count = await repository.GetJoinedProjectCountsAsync(countedUserId, CancellationToken.None);
                var counts = await repository.GetJoinedProjectCountsAsync(new[] { countedUserId }, CancellationToken.None);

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
                var repository = new ProjectMemberRepository(verifyDb, verifyAppDb);

                var result = await repository.GetUserIdsNotCurrentlyActiveMembersAsync(
                    projectId,
                    new[] { "Active-User", "Former-User", "New-User", "New-User", " " },
                    CancellationToken.None);

                result.Should().BeEquivalentTo(new[] { "Former-User", "New-User" });
            }
        }
    }
}
