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
            board.NormalizedName.Should().Be("SPRINT BOARD");
        }

        [Fact]
        public async Task BoardNameExistsAsync_ShouldExcludeCurrentBoard_WhenExcludedBoardIdIsProvided()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Sprint Board");
            var otherBoard = new Board(project.Id, "Planning Board");

            ctx.Projects.Add(project);
            ctx.Boards.AddRange(board, otherBoard);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var ownNameResult = await repo.BoardNameExistsAsync(project.Id, "sprint board", board.Id, CancellationToken.None);
            var otherNameResult = await repo.BoardNameExistsAsync(project.Id, "planning board", board.Id, CancellationToken.None);

            ownNameResult.Should().BeFalse();
            otherNameResult.Should().BeTrue();
        }

        [Fact]
        public async Task BoardNameExistsAsync_ShouldUseNormalizedName()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Sprint Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            board.UpdateInfo("Release Board", null, null, null);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var oldNameResult = await repo.BoardNameExistsAsync(project.Id, "sprint board", CancellationToken.None);
            var newNameResult = await repo.BoardNameExistsAsync(project.Id, "release board", CancellationToken.None);

            oldNameResult.Should().BeFalse();
            newNameResult.Should().BeTrue();
        }

        [Fact]
        public async Task GetByIdForProjectAsync_ShouldReturnTrackedBoard_ForMatchingProject()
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

            var matchingResult = await repo.GetByIdForProjectAsync(project.Id, board.Id, CancellationToken.None);
            var wrongProjectResult = await repo.GetByIdForProjectAsync(otherProject.Id, board.Id, CancellationToken.None);

            matchingResult.Should().BeSameAs(board);
            wrongProjectResult.Should().BeNull();
        }

        [Fact]
        public async Task GetOwnedBoardWithColumnsAsync_ShouldReturnBoardWithColumns_ForOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            board.AddColumn("Backlog");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeSameAs(board);
            result!.Columns.Should().ContainSingle(c => c.Name == "Backlog");
            result.Project.OwnerUserId.Should().Be(OwnerId);
        }

        [Fact]
        public async Task GetOwnedBoardWithColumnsAsync_ShouldReturnNull_ForNonOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetOwnedBoardWithColumnsAsync(board.Id, "another-user", CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetOwnedBoardWithStatusesAsync_ShouldReturnBoardWithStatuses_ForOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            board.AddStatus("Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeSameAs(board);
            result!.Statuses.Should().ContainSingle(status => status.Name == "Open");
            result.Project.OwnerUserId.Should().Be(OwnerId);
        }

        [Fact]
        public async Task GetOwnedBoardWithStatusesAsync_ShouldReturnNull_ForNonOwner()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetOwnedBoardWithStatusesAsync(board.Id, "another-user", CancellationToken.None);

            result.Should().BeNull();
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
        public async Task GetBoardsForUserAsync_ShouldReturnBoards_ForOwnerAndActiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            const string memberId = "member-user";
            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(memberId);
            var activeBoard = new Board(project.Id, "Active Board");
            var inactiveBoard = new Board(project.Id, "Inactive Board");
            inactiveBoard.Deactivate();
            var column = new KanbanCore.Domain.Entities.Column(activeBoard.Id, "Backlog", 1);
            var status = new Status(activeBoard.Id, "Todo");
            var firstTask = new TaskItem(activeBoard.Id, column.Id, status.Id, "First task", 1, DateTime.UtcNow.AddDays(1));
            var secondTask = new TaskItem(activeBoard.Id, column.Id, status.Id, "Second task", 2, DateTime.UtcNow.AddDays(2));

            ctx.Projects.Add(project);
            ctx.Boards.AddRange(activeBoard, inactiveBoard);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(firstTask, secondTask);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var ownerResult = await repo.GetBoardsForUserAsync(project.Id, OwnerId, 1, 20, CancellationToken.None);
            var memberResult = await repo.GetBoardsForUserAsync(project.Id, memberId, 1, 20, CancellationToken.None);

            ownerResult.Items.Select(b => b.Id).Should().BeEquivalentTo(new[] { activeBoard.Id, inactiveBoard.Id });
            memberResult.Items.Select(b => b.Id).Should().BeEquivalentTo(new[] { activeBoard.Id, inactiveBoard.Id });
            ownerResult.Items.Should().Contain(b => !b.IsActive);
            memberResult.Items.Should().Contain(b => !b.IsActive);
            ownerResult.Items.Single(b => b.Id == activeBoard.Id).TaskCount.Should().Be(2);
            ownerResult.Items.Single(b => b.Id == inactiveBoard.Id).TaskCount.Should().Be(0);
            memberResult.Items.Single(b => b.Id == activeBoard.Id).TaskCount.Should().Be(2);
            ownerResult.TotalCount.Should().Be(2);
            memberResult.TotalCount.Should().Be(2);
        }

        [Fact]
        public async Task GetBoardsForUserAsync_ShouldNotReturnBoards_ForInactiveMember()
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

            var result = await repo.GetBoardsForUserAsync(project.Id, memberId, 1, 20, CancellationToken.None);

            result.Items.Should().BeEmpty();
            result.TotalCount.Should().Be(0);
        }

        [Fact]
        public async Task GetBoardsForUserAsync_ShouldSortByActivityThenStartDatePresenceThenStartDateThenUpdatedAtThenId()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var sameStartOld = new Board(project.Id, "Same Start Old", startDate: DateTime.UtcNow.Date.AddDays(1));
            var sameStartNew = new Board(project.Id, "Same Start New", startDate: DateTime.UtcNow.Date.AddDays(1));
            var laterStart = new Board(project.Id, "Later Start", startDate: DateTime.UtcNow.Date.AddDays(2));
            var noStartOld = new Board(project.Id, "No Start Old");
            var noStartNew = new Board(project.Id, "No Start New");
            noStartNew.Deactivate();
            var inactiveEarlierStart = new Board(project.Id, "Inactive Earlier Start", startDate: DateTime.UtcNow.Date);
            inactiveEarlierStart.Deactivate();

            ctx.Projects.Add(project);
            ctx.Boards.AddRange(laterStart, noStartOld, sameStartOld, noStartNew, sameStartNew, inactiveEarlierStart);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardsForUserAsync(project.Id, OwnerId, 1, 20, CancellationToken.None);

            result.Items.Select(b => b.Id).Should().ContainInOrder(
                sameStartNew.Id,
                sameStartOld.Id,
                laterStart.Id,
                noStartOld.Id,
                inactiveEarlierStart.Id,
                noStartNew.Id);
        }

        [Fact]
        public async Task GetBoardsForUserAsync_ShouldUseIdAsFinalTieBreaker()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var startDate = DateTime.UtcNow.Date.AddDays(1);
            var updatedAt = DateTime.UtcNow.Date.AddHours(12);
            var laterId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
            var earlierId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            var laterBoard = new Board(project.Id, "Later Id", startDate: startDate);
            var earlierBoard = new Board(project.Id, "Earlier Id", startDate: startDate);

            typeof(Board).GetProperty(nameof(Board.Id))!.SetValue(laterBoard, laterId);
            typeof(Board).GetProperty(nameof(Board.Id))!.SetValue(earlierBoard, earlierId);
            typeof(Board).GetProperty(nameof(Board.UpdatedAt))!.SetValue(laterBoard, updatedAt);
            typeof(Board).GetProperty(nameof(Board.UpdatedAt))!.SetValue(earlierBoard, updatedAt);

            ctx.Projects.Add(project);
            ctx.Boards.AddRange(laterBoard, earlierBoard);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardsForUserAsync(project.Id, OwnerId, 1, 20, CancellationToken.None);

            result.Items.Select(b => b.Id).Should().ContainInOrder(earlierId, laterId);
        }

        [Fact]
        public async Task GetBoardsForUserAsync_ShouldReturnRequestedPage()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var first = new Board(project.Id, "First", startDate: DateTime.UtcNow.Date.AddDays(1));
            var second = new Board(project.Id, "Second", startDate: DateTime.UtcNow.Date.AddDays(2));
            var third = new Board(project.Id, "Third", startDate: DateTime.UtcNow.Date.AddDays(3));

            ctx.Projects.Add(project);
            ctx.Boards.AddRange(first, second, third);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardsForUserAsync(project.Id, OwnerId, 2, 1, CancellationToken.None);

            result.Items.Should().ContainSingle();
            result.Items[0].Id.Should().Be(second.Id);
            result.Page.Should().Be(2);
            result.PageSize.Should().Be(1);
            result.TotalCount.Should().Be(3);
            result.TotalPages.Should().Be(3);
        }

        [Fact]
        public async Task GetProjectBoardListForUserAsync_ShouldReturnOnlyProjectBoardListFields()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(
                project.Id,
                "Sprint Board",
                "Internal drawer description",
                DateTime.UtcNow.Date.AddDays(-1),
                DateTime.UtcNow.Date.AddDays(1));
            var column = new KanbanCore.Domain.Entities.Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Todo");
            var task = new TaskItem(board.Id, column.Id, status.Id, "First task", 1, DateTime.UtcNow.AddDays(1));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            ctx.TaskItems.Add(task);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetProjectBoardListForUserAsync(project.Id, OwnerId, 1, 20, CancellationToken.None);

            result.Items.Should().ContainSingle();
            result.Items[0].Should().BeEquivalentTo(new
            {
                board.Id,
                board.Name,
                board.StartDate,
                board.EndDate,
                board.IsActive,
                TaskCount = 1
            });
        }

        [Fact]
        public async Task GetBoardDrawerDetailsForUserAsync_ShouldReturnOnlyDrawerFields()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(
                project.Id,
                "Sprint Board",
                "Drawer description",
                DateTime.UtcNow.Date.AddDays(-1),
                DateTime.UtcNow.Date.AddDays(1));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            await ctx.SaveChangesAsync();

            var repo = new BoardRepository(ctx);

            var result = await repo.GetBoardDrawerDetailsForUserAsync(project.Id, board.Id, OwnerId, CancellationToken.None);

            result.Should().NotBeNull();
            result!.Should().BeEquivalentTo(new
            {
                board.Id,
                board.Name,
                board.Description,
                board.StartDate,
                board.EndDate,
                board.IsActive,
                board.CreatedAt,
                board.UpdatedAt,
                board.Version
            });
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

        [Fact]
        public async Task SaveChangesAsync_ThrowsConcurrencyException_WhenUnderlyingStoreDetectsConflict()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new ConcurrencyThrowingKanbanDbContext(options);
            var repo = new BoardRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Board was modified by another user.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateBoardNameException_ForNormalizedNameIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Boards_ProjectId_NormalizedName");
            var repo = new BoardRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Board name already exists.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateColumnNameException_ForNormalizedNameIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Columns_BoardId_NormalizedName");
            var repo = new BoardRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Column name already exists.");
        }
    }
}
