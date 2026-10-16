using FluentAssertions;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Tests.Domain
{
    public class BoardTests
    {
        private static readonly Guid ProjectId = Guid.NewGuid();
        [Fact]
        public void Ctor_ShouldCreateActiveBoard_WithTimestamps()
        {
            var board = CreateValidBoard();

            board.Id.Should().NotBeEmpty();
            board.ProjectId.Should().Be(ProjectId);
            board.IsActive.Should().BeTrue();
            board.NormalizedName.Should().Be("TEST BOARD");

            var now = DateTime.UtcNow;
            board.CreatedAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
            board.UpdatedAt.Should().BeCloseTo(now, TimeSpan.FromSeconds(2));
        }

        [Fact]
        public void Ctor_ShouldThrow_WhenDescriptionExceedsMaxLength()
        {
            var tooLong = new string('A', BoardConstants.DescriptionMaxLength + 1);

            var act = () => CreateValidBoard(description: tooLong);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage($"*at most {BoardConstants.DescriptionMaxLength}*");
        }

        [Fact]
        public void UpdateInfo_ShouldThrow_WhenDescriptionExceedsMaxLength()
        {
            var board = CreateValidBoard();
            var tooLong = new string('A', BoardConstants.DescriptionMaxLength + 1);

            var act = () => board.UpdateInfo("Updated Board", tooLong, null, null);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage($"*at most {BoardConstants.DescriptionMaxLength}*");
        }

        [Fact]
        public void UpdateInfo_ShouldUpdateAllEditableFields()
        {
            var board = CreateValidBoard();
            var beforeUpdate = board.UpdatedAt;

            var startDate = DateTime.UtcNow;
            var endDate = startDate.AddDays(7);

            board.UpdateInfo("Updated Board", "Updated Description", startDate, endDate);

            board.Name.Should().Be("Updated Board");
            board.NormalizedName.Should().Be("UPDATED BOARD");
            board.Description.Should().Be("Updated Description");
            board.StartDate.Should().Be(startDate);
            board.EndDate.Should().Be(endDate);
            board.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }

        [Fact]
        public void AddColumn_ShouldAppend_WhenBoardHasNoColumns()
        {
            var board = CreateValidBoard();
            
            var result = board.AddColumn("Backlog");

            result.Order.Should().Be(1);
            board.Columns.Should().ContainSingle(c => c.Name == "Backlog" && c.Order == 1);
        }

        [Fact]
        public void AddColumn_ShouldAppend_WhenBoardAlreadyHasColumns()
        {
            var board = CreateValidBoard();
            board.AddColumn("Backlog");

            var result = board.AddColumn("Done");

            result.Order.Should().Be(2);
            board.Columns.OrderBy(c => c.Order).Select(c => c.Order).Should().Equal(1, 2);
        }

        [Fact]
        public void AddColumn_ShouldAppend_FromMaxExistingOrder_WhenOrdersAreSparse()
        {
            var board = CreateValidBoard();
            board.Columns.Add(new Column(board.Id, "Backlog", 1));
            board.Columns.Add(new Column(board.Id, "Done", 3));

            var result = board.AddColumn("In Progress");

            result.Order.Should().Be(4);
            board.Columns.OrderBy(c => c.Order).Select(c => c.Order).Should().Equal(1, 3, 4);
        }

        [Fact]
        public void GetStatus_ShouldReturnPending_WhenStartDateIsNull()
        {
            var board = CreateValidBoard();

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Pending);
        }

        [Fact]
        public void GetStatus_ShouldReturnPending_WhenStartDateIsAfterCurrentUtcDate()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today.AddDays(1));

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Pending);
        }

        [Fact]
        public void GetStatus_ShouldReturnOngoing_WhenStartDateIsCurrentUtcDateAndEndDateIsNull()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today);

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Ongoing);
        }

        [Fact]
        public void GetStatus_ShouldReturnOngoing_WhenStartDateIsBeforeCurrentUtcDateAndEndDateIsAfterCurrentUtcDate()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today.AddDays(-1), endDate: today.AddDays(1));

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Ongoing);
        }

        [Fact]
        public void GetStatus_ShouldReturnOngoing_WhenStartDateIsCurrentUtcDateAndEndDateIsAfterCurrentUtcDate()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today, endDate: today.AddDays(1));

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Ongoing);
        }

        [Fact]
        public void GetStatus_ShouldReturnOngoing_WhenStartDateIsBeforeCurrentUtcDateAndEndDateIsCurrentUtcDate()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today.AddDays(-1), endDate: today);

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Ongoing);
        }

        [Fact]
        public void GetStatus_ShouldReturnOngoing_WhenStartDateAndEndDateAreCurrentUtcDate()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today, endDate: today);

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Ongoing);
        }

        [Fact]
        public void GetStatus_ShouldReturnOverdue_WhenEndDateIsBeforeCurrentUtcDate()
        {
            var today = DateTime.UtcNow.Date;
            var board = CreateValidBoard(startDate: today.AddDays(-2), endDate: today.AddDays(-1));

            var status = board.GetStatus();

            status.Should().Be(BoardStatus.Overdue);
        }

        [Theory]
        [InlineData(true, BoardStatus.Pending)]
        [InlineData(false, BoardStatus.Finished)]
        public void GetStatus_ShouldIgnoreInactiveIncompleteTasks(
            bool incompleteTaskIsActive,
            BoardStatus expectedStatus)
        {
            var board = CreateValidBoard();
            var done = board.AddStatus("Done", outcome: StatusOutcome.Completed);
            var open = board.AddStatus("Open");
            AddTask(board, done, "Completed task");
            var incompleteTask = AddTask(board, open, "Incomplete task");
            incompleteTask.SetActiveState(incompleteTaskIsActive);

            board.GetStatus().Should().Be(expectedStatus);
        }

        [Theory]
        [InlineData(-2)]
        [InlineData(2)]
        public void GetStatus_ShouldPrioritizeCompletionOverSchedule(int startDateOffsetDays)
        {
            var startDate = DateTime.UtcNow.Date.AddDays(startDateOffsetDays);
            var board = CreateValidBoard(startDate: startDate, endDate: startDate.AddDays(1));
            var done = board.AddStatus("Done", outcome: StatusOutcome.Completed);
            AddTask(board, done, "Completed task");

            board.GetStatus().Should().Be(BoardStatus.Finished);
        }

        [Fact]
        public void AddStatus_ShouldCreateStatusForBoard()
        {
            var board = CreateValidBoard();

            var status = board.AddStatus("Open");

            status.BoardId.Should().Be(board.Id);
            status.Name.Should().Be("Open");
            board.Statuses.Should().ContainSingle(s => s.Id == status.Id);
        }

        private static Board CreateValidBoard(
            Guid? projectId = null,
            string name = "Test Board",
            string? description = "Test Description",
            DateTime? startDate = null,
            DateTime? endDate = null)
        {
            return new Board(projectId ?? ProjectId, name, description, startDate, endDate);
        }

        private static TaskItem AddTask(Board board, Status status, string title)
        {
            var task = new TaskItem(board.Id, Guid.NewGuid(), status.Id, title, 1, DateTime.UtcNow);
            // Persistence populates the status navigation when reading a board.
            typeof(TaskItem).GetProperty(nameof(TaskItem.Status))!.SetValue(task, status);
            board.TaskItems.Add(task);
            return task;
        }
    }
}
