using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Tests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KanbanCore.Tests.Infrastructure
{
    public class StatusRepositoryTests
    {
        private const string OwnerId = "owner-user";

        private static DbContextOptions<KanbanDbContext> NewInMemoryOptions()
        {
            return new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase(databaseName: $"status-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
        }

        [Fact]
        public async Task GetStatusesForBoardForUserAsync_ShouldReturnStatusesOrderedByName_ForOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var open = new Status(board.Id, "Open");
            var blocked = new Status(board.Id, "Blocked");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Statuses.AddRange(open, blocked);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            var result = await repo.GetStatusesForBoardForUserAsync(board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeNull();
            result!.Select(x => x.Name).Should().Equal("Blocked", "Open");
        }

        [Fact]
        public async Task GetStatusesForBoardForUserAsync_ShouldReturnStatuses_ForActiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            const string memberId = "member-user";
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(memberId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Statuses.Add(status);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            var result = await repo.GetStatusesForBoardForUserAsync(board.Id, memberId, CancellationToken.None);

            result.Should().ContainSingle(x => x.Id == status.Id);
        }

        [Fact]
        public async Task GetStatusesForBoardForUserAsync_ShouldReturnEmptyList_ForAccessibleBoardWithoutStatuses()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            var result = await repo.GetStatusesForBoardForUserAsync(board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeNull();
            result.Should().BeEmpty();
        }

        [Theory]
        [InlineData("inactive-member")]
        [InlineData("outsider")]
        public async Task GetStatusesForBoardForUserAsync_ShouldReturnNull_ForUsersWithoutActiveAccess(string userId)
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

            var repo = new StatusRepository(ctx);

            var result = await repo.GetStatusesForBoardForUserAsync(board.Id, userId, CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task AddAsync_ShouldPersistStatus()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            await repo.AddAsync(status, CancellationToken.None);
            await repo.SaveChangesAsync(CancellationToken.None);

            var persisted = await ctx.Statuses.AsNoTracking().SingleAsync(s => s.Id == status.Id);
            persisted.BoardId.Should().Be(board.Id);
            persisted.Name.Should().Be("Open");
            persisted.NormalizedName.Should().Be("OPEN");
        }

        [Fact]
        public async Task GetOwnedStatusWithBoardAsync_ShouldReturnStatus_ForOwnerOnly()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Statuses.Add(status);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            var ownedResult = await repo.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, CancellationToken.None);
            var otherResult = await repo.GetOwnedStatusWithBoardAsync(status.Id, "other-user", CancellationToken.None);

            ownedResult.Should().NotBeNull();
            ownedResult!.Board.Project.OwnerUserId.Should().Be(OwnerId);
            otherResult.Should().BeNull();
        }

        [Fact]
        public async Task StatusNameExistsAsync_ShouldMatchNormalizedNameAndExcludeCurrentStatus()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var open = new Status(board.Id, "Open");
            var done = new Status(board.Id, "Done");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Statuses.AddRange(open, done);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            var existing = await repo.StatusNameExistsAsync(board.Id, "  open  ", done.Id, CancellationToken.None);
            var excluded = await repo.StatusNameExistsAsync(board.Id, "open", open.Id, CancellationToken.None);

            existing.Should().BeTrue();
            excluded.Should().BeFalse();
        }

        [Fact]
        public async Task StatusHasTasksAsync_ShouldReturnTrue_WhenStatusIsUsedByTask()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(
                board.Id,
                column.Id,
                status.Id,
                "Task",
                1,
                DateTime.UtcNow.AddDays(1));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            ctx.TaskItems.Add(task);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            var result = await repo.StatusHasTasksAsync(board.Id, status.Id, CancellationToken.None);

            result.Should().BeTrue();
        }

        [Fact]
        public async Task Remove_ShouldStageDeletionUntilCallerSaves()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Statuses.Add(status);
            await ctx.SaveChangesAsync();

            var repo = new StatusRepository(ctx);

            repo.SetOriginalXmin(status, status.Version);
            repo.Remove(status);

            (await ctx.Statuses.AsNoTracking().AnyAsync(s => s.Id == status.Id)).Should().BeTrue();

            await repo.SaveChangesAsync(CancellationToken.None);

            var exists = await ctx.Statuses.AsNoTracking().AnyAsync(s => s.Id == status.Id);
            exists.Should().BeFalse();
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateStatusNameException_ForNormalizedNameIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Statuses_BoardId_NormalizedName");
            var repo = new StatusRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Status name already exists.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsConcurrencyException_ForConcurrencyConflict()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new ConcurrencyThrowingKanbanDbContext(options);
            var repo = new StatusRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Status was modified by another user.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsConflictException_ForBoardForeignKeyViolation()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new ForeignKeyViolationThrowingKanbanDbContext(options);
            var repo = new StatusRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Board no longer exists.");
        }
    }
}
