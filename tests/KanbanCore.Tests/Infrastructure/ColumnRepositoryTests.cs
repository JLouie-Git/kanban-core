using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Tests.Common;
using Microsoft.EntityFrameworkCore;

namespace KanbanCore.Tests.Infrastructure
{
    public class ColumnRepositoryTests
    {
        private const string OwnerId = "owner-user";

        private static DbContextOptions<KanbanDbContext> NewInMemoryOptions()
        {
            return new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase(databaseName: $"column-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        [Fact]
        public async Task GetColumnsForBoardForUserAsync_ShouldReturnColumnsOrderedByDisplayOrder_ForOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var last = new Column(board.Id, "Done", 3);
            var first = new Column(board.Id, "Backlog", 1);
            var middle = new Column(board.Id, "In Progress", 2);

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.AddRange(last, first, middle);
            await ctx.SaveChangesAsync();

            var repo = new ColumnRepository(ctx);

            var result = await repo.GetColumnsForBoardForUserAsync(board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeNull();
            result!.Select(x => x.Name).Should().Equal("Backlog", "In Progress", "Done");
            result.Select(x => x.Order).Should().Equal(1, 2, 3);
        }

        [Fact]
        public async Task GetColumnsForBoardForUserAsync_ShouldReturnColumns_ForActiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            const string memberId = "member-user";
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(memberId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            await ctx.SaveChangesAsync();

            var repo = new ColumnRepository(ctx);

            var result = await repo.GetColumnsForBoardForUserAsync(board.Id, memberId, CancellationToken.None);

            result.Should().ContainSingle(x => x.Id == column.Id);
        }

        [Fact]
        public async Task GetColumnsForBoardForUserAsync_ShouldReturnEmptyList_ForAccessibleBoardWithoutColumns()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new ColumnRepository(ctx);

            var result = await repo.GetColumnsForBoardForUserAsync(board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeNull();
            result.Should().BeEmpty();
        }

        [Theory]
        [InlineData("inactive-member")]
        [InlineData("outsider")]
        public async Task GetColumnsForBoardForUserAsync_ShouldReturnNull_ForUsersWithoutActiveAccess(string userId)
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            project.AddMember("inactive-member");
            project.RemoveMember("inactive-member");
            var board = new Board(project.Id, "Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new ColumnRepository(ctx);

            var result = await repo.GetColumnsForBoardForUserAsync(board.Id, userId, CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetOwnedColumnWithBoardAsync_ShouldReturnColumn_ForOwnerOnly()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            const string memberId = "member-user";
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(memberId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            await ctx.SaveChangesAsync();

            var repo = new ColumnRepository(ctx);

            var ownerResult = await repo.GetOwnedColumnWithBoardAsync(column.Id, OwnerId, CancellationToken.None);
            var memberResult = await repo.GetOwnedColumnWithBoardAsync(column.Id, memberId, CancellationToken.None);

            ownerResult.Should().NotBeNull();
            ownerResult!.Id.Should().Be(column.Id);
            ownerResult.Board.Project.OwnerUserId.Should().Be(OwnerId);
            memberResult.Should().BeNull();
        }

        [Fact]
        public async Task ColumnNameExistsAsync_ShouldMatchCaseInsensitiveNameAndExcludeCurrentColumn()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var backlog = new Column(board.Id, "Backlog", 1);
            var done = new Column(board.Id, "Done", 2);
            var otherBoard = new Board(project.Id, "Other Board");
            var otherBoardDone = new Column(otherBoard.Id, "Done", 1);

            ctx.Projects.Add(project);
            ctx.Boards.AddRange(board, otherBoard);
            ctx.Columns.AddRange(backlog, done, otherBoardDone);
            await ctx.SaveChangesAsync();

            var repo = new ColumnRepository(ctx);

            var duplicate = await repo.ColumnNameExistsAsync(board.Id, "done", backlog.Id, CancellationToken.None);
            var excludedCurrent = await repo.ColumnNameExistsAsync(board.Id, "BACKLOG", backlog.Id, CancellationToken.None);

            duplicate.Should().BeTrue();
            excludedCurrent.Should().BeFalse();
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateColumnNameException_ForNormalizedNameIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Columns_BoardId_NormalizedName");
            var repo = new ColumnRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Column name already exists.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsConcurrencyException_ForConcurrencyConflict()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new ConcurrencyThrowingKanbanDbContext(options);
            var repo = new ColumnRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Column was modified by another user.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsOrderAllocationException_ForOrderIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Columns_BoardId_Order");
            var repo = new ColumnRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ColumnOrderAllocationException>();
        }
    }
}
