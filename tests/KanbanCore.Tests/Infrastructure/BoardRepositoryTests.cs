using FluentAssertions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Tests.Infrastructure
{
    public class BoardRepositoryTests
    {
        private const string OwnerId = "owner-user";

        private static DbContextOptions<KanbanDbContext> NewInMemoryOptions()
        {
            return new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase(databaseName: $"board-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        [Fact]
        public async Task BoardNameExistsAsync_ShouldMatchCaseInsensitiveWithinProject()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var otherProject = new Project("Other Project", "Description", OwnerId);
            var board = new Board(project.Id, "Sprint Board");

            ctx.Projects.AddRange(project, otherProject);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var sameProjectResult = await repo.BoardNameExistsAsync(project.Id, "sprint board", CancellationToken.None);
            var otherProjectResult = await repo.BoardNameExistsAsync(otherProject.Id, "sprint board", CancellationToken.None);

            sameProjectResult.Should().BeTrue();
            otherProjectResult.Should().BeFalse();
        }
    }
}
