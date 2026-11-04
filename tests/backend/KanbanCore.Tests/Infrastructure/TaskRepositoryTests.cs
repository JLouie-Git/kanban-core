using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Persistence;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Tests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KanbanCore.Tests.Infrastructure
{
    public class TaskRepositoryTests
    {
        private const string OwnerId = "owner-user";
        private const string MemberId = "member-user";
        private const string InactiveMemberId = "inactive-member-user";
        private const string OutsiderId = "outsider-user";
        private const string AdminId = "admin-user";

        private static DbContextOptions<KanbanDbContext> NewInMemoryOptions()
        {
            return new DbContextOptionsBuilder<KanbanDbContext>()
                .UseInMemoryDatabase(databaseName: $"task-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
        }

        private static DbContextOptions<AppDbContext> NewInMemoryAppOptions()
        {
            return new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName: $"task-identity-tests-{Guid.NewGuid()}")
                .EnableSensitiveDataLogging()
                .Options;
        }

        private static TaskRepository NewRepository(KanbanDbContext ctx)
            => new(ctx, new AppDbContext(NewInMemoryAppOptions()));

        [Fact]
        public async Task AddAtOrderAsync_ShouldInsertTaskAtRequestedOrder_AndKeepOrdersContiguous()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var first = new TaskItem(board.Id, column.Id, status.Id, "First", 1, DateTime.UtcNow.AddDays(1));
            var second = new TaskItem(board.Id, column.Id, status.Id, "Second", 2, DateTime.UtcNow.AddDays(2));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(first, second);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);
            var created = new TaskItem(
                board.Id,
                column.Id,
                status.Id,
                "Inserted",
                2,
                DateTime.UtcNow.AddDays(3));

            await repo.AddAtOrderAsync(created, CancellationToken.None);

            created.Order.Should().Be(2);

            var persisted = await ctx.TaskItems
                .Where(task => task.ColumnId == column.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();

            persisted.Select(task => task.Title).Should().Equal("First", "Inserted", "Second");
            persisted.Select(task => task.Order).Should().Equal(1, 2, 3);
        }

        [Fact]
        public async Task AddAtOrderAsync_ShouldAppendTask_WhenOrderExceedsCurrentMax()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var first = new TaskItem(board.Id, column.Id, status.Id, "First", 1, DateTime.UtcNow.AddDays(1));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            ctx.TaskItems.Add(first);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);
            var created = new TaskItem(
                board.Id,
                column.Id,
                status.Id,
                "Second",
                99,
                DateTime.UtcNow.AddDays(2));

            await repo.AddAtOrderAsync(created, CancellationToken.None);

            created.Order.Should().Be(2);
        }

        [Fact]
        public async Task MoveToPositionAsync_ShouldReorderTaskWithinSameColumn_AndKeepOrdersContiguous()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var first = new TaskItem(board.Id, column.Id, status.Id, "First", 1, DateTime.UtcNow.AddDays(1));
            var second = new TaskItem(board.Id, column.Id, status.Id, "Second", 2, DateTime.UtcNow.AddDays(2));
            var third = new TaskItem(board.Id, column.Id, status.Id, "Third", 3, DateTime.UtcNow.AddDays(3));
            var fourth = new TaskItem(board.Id, column.Id, status.Id, "Fourth", 4, DateTime.UtcNow.AddDays(4));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(first, second, third, fourth);
            await ctx.SaveChangesAsync();
            var fourthUpdatedAt = fourth.UpdatedAt;

            var repo = NewRepository(ctx);

            await repo.MoveToPositionAsync(third, column.Id, 1, third.Version, CancellationToken.None);

            var persisted = await ctx.TaskItems
                .Where(task => task.ColumnId == column.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();

            persisted.Select(task => task.Title).Should().Equal("Third", "First", "Second", "Fourth");
            persisted.Select(task => task.Order).Should().Equal(1, 2, 3, 4);
            fourth.UpdatedAt.Should().Be(fourthUpdatedAt);
        }

        [Fact]
        public async Task MoveToPositionAsync_ShouldMoveTaskAcrossColumns_CompactOldColumn_AndShiftNewColumn()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var backlog = new Column(board.Id, "Backlog", 1);
            var doing = new Column(board.Id, "Doing", 2);
            var status = new Status(board.Id, "Open");
            var backlogFirst = new TaskItem(board.Id, backlog.Id, status.Id, "Backlog First", 1, DateTime.UtcNow.AddDays(1));
            var moved = new TaskItem(board.Id, backlog.Id, status.Id, "Moved", 2, DateTime.UtcNow.AddDays(2));
            var backlogThird = new TaskItem(board.Id, backlog.Id, status.Id, "Backlog Third", 3, DateTime.UtcNow.AddDays(3));
            var doingFirst = new TaskItem(board.Id, doing.Id, status.Id, "Doing First", 1, DateTime.UtcNow.AddDays(1));
            var doingSecond = new TaskItem(board.Id, doing.Id, status.Id, "Doing Second", 2, DateTime.UtcNow.AddDays(2));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.AddRange(backlog, doing);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(backlogFirst, moved, backlogThird, doingFirst, doingSecond);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);

            await repo.MoveToPositionAsync(moved, doing.Id, 2, moved.Version, CancellationToken.None);

            moved.ColumnId.Should().Be(doing.Id);
            moved.Order.Should().Be(2);

            var backlogTasks = await ctx.TaskItems
                .Where(task => task.ColumnId == backlog.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();
            var doingTasks = await ctx.TaskItems
                .Where(task => task.ColumnId == doing.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();

            backlogTasks.Select(task => task.Title).Should().Equal("Backlog First", "Backlog Third");
            backlogTasks.Select(task => task.Order).Should().Equal(1, 2);
            doingTasks.Select(task => task.Title).Should().Equal("Doing First", "Moved", "Doing Second");
            doingTasks.Select(task => task.Order).Should().Equal(1, 2, 3);
        }

        [Fact]
        public async Task MoveToPositionAsync_ShouldAppendTask_WhenOrderExceedsTargetColumnMax()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var backlog = new Column(board.Id, "Backlog", 1);
            var doing = new Column(board.Id, "Doing", 2);
            var status = new Status(board.Id, "Open");
            var moved = new TaskItem(board.Id, backlog.Id, status.Id, "Moved", 1, DateTime.UtcNow.AddDays(1));
            var doingFirst = new TaskItem(board.Id, doing.Id, status.Id, "Doing First", 1, DateTime.UtcNow.AddDays(1));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.AddRange(backlog, doing);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(moved, doingFirst);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);

            await repo.MoveToPositionAsync(moved, doing.Id, 99, moved.Version, CancellationToken.None);

            moved.ColumnId.Should().Be(doing.Id);
            moved.Order.Should().Be(2);

            var doingOrders = await ctx.TaskItems
                .Where(task => task.ColumnId == doing.Id)
                .OrderBy(task => task.Order)
                .Select(task => task.Order)
                .ToListAsync();

            doingOrders.Should().Equal(1, 2);
        }

        [Fact]
        public async Task DeleteAndCompactAsync_ShouldHardDeleteTask_AndCompactRemainingColumnOrders()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var backlog = new Column(board.Id, "Backlog", 1);
            var doing = new Column(board.Id, "Doing", 2);
            var status = new Status(board.Id, "Open");
            var first = new TaskItem(board.Id, backlog.Id, status.Id, "First", 1, DateTime.UtcNow.AddDays(1));
            var deleted = new TaskItem(board.Id, backlog.Id, status.Id, "Deleted", 2, DateTime.UtcNow.AddDays(2));
            deleted.SetActiveState(false);
            var third = new TaskItem(board.Id, backlog.Id, status.Id, "Third", 3, DateTime.UtcNow.AddDays(3));
            var otherColumn = new TaskItem(board.Id, doing.Id, status.Id, "Other Column", 1, DateTime.UtcNow.AddDays(1));

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.AddRange(backlog, doing);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(first, deleted, third, otherColumn);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);

            await repo.DeleteAndCompactAsync(deleted, deleted.Version, CancellationToken.None);

            var deletedExists = await ctx.TaskItems.AnyAsync(task => task.Id == deleted.Id);
            deletedExists.Should().BeFalse();

            var backlogTasks = await ctx.TaskItems
                .Where(task => task.ColumnId == backlog.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();
            var doingTasks = await ctx.TaskItems
                .Where(task => task.ColumnId == doing.Id)
                .OrderBy(task => task.Order)
                .Select(task => new { task.Title, task.Order })
                .ToListAsync();

            backlogTasks.Select(task => task.Title).Should().Equal("First", "Third");
            backlogTasks.Select(task => task.Order).Should().Equal(1, 2);
            doingTasks.Select(task => task.Title).Should().Equal("Other Column");
            doingTasks.Select(task => task.Order).Should().Equal(1);
        }

        [Fact]
        public async Task GetBoardForTaskCreateAsync_ShouldReturnBoard_ForActiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(MemberId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);

            var result = await repo.GetBoardForTaskCreateAsync(
                board.Id,
                column.Id,
                MemberId,
                CancellationToken.None);

            result.Should().NotBeNull();
            result!.Id.Should().Be(board.Id);
            result.Statuses.Should().ContainSingle(s => s.Id == status.Id);
        }

        [Fact]
        public async Task GetBoardForTaskCreateAsync_ShouldReturnNull_ForInactiveMember()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(MemberId);
            project.RemoveMember(MemberId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);

            var result = await repo.GetBoardForTaskCreateAsync(
                board.Id,
                column.Id,
                MemberId,
                CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetBoardForTaskCreateAsync_ShouldReturnNull_ForUnrelatedAdminUser()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.Add(column);
            ctx.Statuses.Add(status);
            await ctx.SaveChangesAsync();

            var repo = NewRepository(ctx);

            var result = await repo.GetBoardForTaskCreateAsync(
                board.Id,
                column.Id,
                AdminId,
                CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetTasksForColumnForUserAsync_ShouldReturnColumnTasksInOrder_ForOwnerAndActiveMemberOnly()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new KanbanDbContext(options);
            await using var appCtx = new AppDbContext(NewInMemoryAppOptions());

            var project = new Project("Project", "Description", OwnerId);
            project.AddMember(MemberId);
            project.AddMember(InactiveMemberId);
            project.RemoveMember(InactiveMemberId);

            var board = new Board(project.Id, "Board");
            var backlog = new Column(board.Id, "Backlog", 1);
            var doing = new Column(board.Id, "Doing", 2);
            var status = new Status(board.Id, "Open");

            var third = new TaskItem(board.Id, backlog.Id, status.Id, "Third", 3, DateTime.UtcNow.AddDays(3));
            var first = new TaskItem(board.Id, backlog.Id, status.Id, "First", 1, DateTime.UtcNow.AddDays(1), assigneeUserId: MemberId);
            var second = new TaskItem(board.Id, backlog.Id, status.Id, "Second", 2, DateTime.UtcNow.AddDays(2));
            var otherColumn = new TaskItem(board.Id, doing.Id, status.Id, "Other Column", 1, DateTime.UtcNow.AddDays(1));
            var memberUser = new ApplicationUser
            {
                Id = MemberId,
                UserName = "member-user-name",
                Email = "member@example.test"
            };
            memberUser.SetDisplayName("Member Display");

            ctx.Projects.Add(project);
            ctx.Boards.Add(board);
            ctx.Columns.AddRange(backlog, doing);
            ctx.Statuses.Add(status);
            ctx.TaskItems.AddRange(third, first, second, otherColumn);
            appCtx.Users.Add(memberUser);
            await ctx.SaveChangesAsync();
            await appCtx.SaveChangesAsync();

            var repo = new TaskRepository(ctx, appCtx);

            var ownerTasks = await repo.GetTasksForColumnForUserAsync(
                board.Id,
                backlog.Id,
                OwnerId,
                CancellationToken.None);

            ownerTasks.Should().NotBeNull();
            ownerTasks!.Select(task => task.Title).Should().Equal("First", "Second", "Third");
            ownerTasks.Select(task => task.Order).Should().Equal(1, 2, 3);
            ownerTasks.Should().OnlyContain(task => task.ColumnId == backlog.Id);
            ownerTasks[0].AssigneeUserId.Should().Be(MemberId);
            ownerTasks[0].AssigneeDisplayName.Should().Be("Member Display");
            ownerTasks[0].AssigneeUserName.Should().Be("member-user-name");

            var memberTasks = await repo.GetTasksForColumnForUserAsync(
                board.Id,
                backlog.Id,
                MemberId,
                CancellationToken.None);
            memberTasks.Should().NotBeNull();
            memberTasks!.Select(task => task.Title).Should().Equal("First", "Second", "Third");

            var inactiveMemberTasks = await repo.GetTasksForColumnForUserAsync(
                board.Id,
                backlog.Id,
                InactiveMemberId,
                CancellationToken.None);
            inactiveMemberTasks.Should().BeNull();

            var outsiderTasks = await repo.GetTasksForColumnForUserAsync(
                board.Id,
                backlog.Id,
                OutsiderId,
                CancellationToken.None);
            outsiderTasks.Should().BeNull();
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsDuplicateTaskTitleException_ForNormalizedTitleIndex()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new UniqueViolationThrowingKanbanDbContext(
                options,
                "IX_Tasks_BoardId_NormalizedTitle");
            var repo = NewRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConflictException>()
                .WithMessage("Task title already exists.");
        }

        [Fact]
        public async Task SaveChangesAsync_ThrowsConcurrencyException_ForConcurrencyConflict()
        {
            var options = NewInMemoryOptions();
            await using var ctx = new ConcurrencyThrowingKanbanDbContext(options);
            var repo = NewRepository(ctx);

            var act = async () => await repo.SaveChangesAsync(CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Task was modified by another user.");
        }

        [Fact]
        public async Task AddAtOrderAsync_ThrowsConcurrencyException_ForSerializationFailure()
        {
            var options = NewInMemoryOptions();

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");

            await using (var seedCtx = new KanbanDbContext(options))
            {
                seedCtx.Projects.Add(project);
                seedCtx.Boards.Add(board);
                seedCtx.Columns.Add(column);
                seedCtx.Statuses.Add(status);
                await seedCtx.SaveChangesAsync();
            }

            await using var ctx = new SerializationFailureThrowingKanbanDbContext(options);
            var repo = NewRepository(ctx);
            var task = new TaskItem(
                board.Id,
                column.Id,
                status.Id,
                "Task",
                1,
                DateTime.UtcNow.AddDays(1));

            var act = async () => await repo.AddAtOrderAsync(task, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Task order was modified by another user.");
        }

        [Fact]
        public async Task MoveToPositionAsync_ThrowsConcurrencyException_ForSerializationFailure()
        {
            var options = NewInMemoryOptions();

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));

            await using (var seedCtx = new KanbanDbContext(options))
            {
                seedCtx.Projects.Add(project);
                seedCtx.Boards.Add(board);
                seedCtx.Columns.Add(column);
                seedCtx.Statuses.Add(status);
                seedCtx.TaskItems.Add(task);
                await seedCtx.SaveChangesAsync();
            }

            await using var ctx = new SerializationFailureThrowingKanbanDbContext(options);
            var repo = NewRepository(ctx);
            var persistedTask = await ctx.TaskItems.SingleAsync(t => t.Id == task.Id);

            var act = async () => await repo.MoveToPositionAsync(
                persistedTask,
                column.Id,
                1,
                persistedTask.Version,
                CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Task order was modified by another user.");
        }

        [Fact]
        public async Task DeleteAndCompactAsync_ThrowsConcurrencyException_ForSerializationFailure()
        {
            var options = NewInMemoryOptions();

            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var column = new Column(board.Id, "Backlog", 1);
            var status = new Status(board.Id, "Open");
            var task = new TaskItem(board.Id, column.Id, status.Id, "Task", 1, DateTime.UtcNow.AddDays(1));
            task.SetActiveState(false);

            await using (var seedCtx = new KanbanDbContext(options))
            {
                seedCtx.Projects.Add(project);
                seedCtx.Boards.Add(board);
                seedCtx.Columns.Add(column);
                seedCtx.Statuses.Add(status);
                seedCtx.TaskItems.Add(task);
                await seedCtx.SaveChangesAsync();
            }

            await using var ctx = new SerializationFailureThrowingKanbanDbContext(options);
            var repo = NewRepository(ctx);
            var persistedTask = await ctx.TaskItems.SingleAsync(t => t.Id == task.Id);

            persistedTask.SetActiveState(false);

            var act = async () => await repo.DeleteAndCompactAsync(
                persistedTask,
                persistedTask.Version,
                CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Task order was modified by another user.");
        }
    }
}
