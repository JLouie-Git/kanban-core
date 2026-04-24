using FluentAssertions;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Tests.Domain
{
    public class BoardTests
    {
        private static readonly Guid ProjectId = Guid.NewGuid();
        private static Board CreateValidBoard(
            Guid? projectId = null,
            string name = "Test Board",
            string? description = "Test Description",
            DateTime? startDate = null,
            DateTime? endDate = null)
        {
            return new Board(projectId ?? ProjectId, name, description, startDate, endDate);
        }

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
        public void AddColumn_ShouldInsertAtRequestedOrder_AndKeepOrdersContiguous()
        {
            var board = CreateValidBoard();
            var first = board.AddColumn("Backlog", 1);
            var third = board.AddColumn("Done", 2);

            var inserted = board.AddColumn("In Progress", 2);

            inserted.Order.Should().Be(2);
            board.Columns.OrderBy(c => c.Order).Select(c => c.Name).Should().Equal("Backlog", "In Progress", "Done");
            board.Columns.OrderBy(c => c.Order).Select(c => c.Order).Should().Equal(1, 2, 3);
            first.Order.Should().Be(1);
            third.Order.Should().Be(3);
        }

        [Fact]
        public void AddColumn_ShouldAppend_WhenRequestedOrderExceedsCurrentLength()
        {
            var board = CreateValidBoard();
            board.AddColumn("Backlog", 1);

            var result = board.AddColumn("Done", 99);

            result.Order.Should().Be(2);
            board.Columns.OrderBy(c => c.Order).Select(c => c.Order).Should().Equal(1, 2);
        }

        [Fact]
        public void AddColumn_ShouldThrow_WhenOrderIsLessThanOne()
        {
            var board = CreateValidBoard();

            var act = () => board.AddColumn("Backlog", 0);

            act.Should()
                .Throw<ArgumentException>()
                .WithMessage("*greater than or equal to 1*");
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
    }
}
