using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Tests.Common;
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

        [Fact]
        public async Task GetBoardDetailsForUserAsync_ShouldReturnBoard_ForOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Sprint Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardDetailsForUserAsync(project.Id, board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeNull();
            result!.Id.Should().Be(board.Id);
            result.ProjectId.Should().Be(project.Id);
        }

        [Fact]
        public async Task GetBoardDetailsForUserAsync_ShouldReturnBoard_ForActiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            const string memberId = "member-user";
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(memberId);
            var board = new Board(project.Id, "Sprint Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardDetailsForUserAsync(project.Id, board.Id, memberId, CancellationToken.None);

            result.Should().NotBeNull();
            result!.Id.Should().Be(board.Id);
        }

        [Fact]
        public async Task GetBoardDetailsForUserAsync_ShouldNotReturnBoard_ForInactiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            const string memberId = "member-user";
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(memberId);
            project.RemoveMember(memberId);
            var board = new Board(project.Id, "Sprint Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardDetailsForUserAsync(project.Id, board.Id, memberId, CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetBoardDetailsForUserAsync_ShouldNotReturnBoard_WhenBoardDoesNotBelongToProject()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var otherProject = new Project("Other Project", "Description", OwnerId);
            var board = new Board(otherProject.Id, "Sprint Board");

            ctx.Projects.AddRange(project, otherProject);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardDetailsForUserAsync(project.Id, board.Id, OwnerId, CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateBoardNameException_ForCaseInsensitiveIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Boards_ProjectId_Name_CI");
            var repo = new BoardRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Board name already exists.");
        }
    }
}
