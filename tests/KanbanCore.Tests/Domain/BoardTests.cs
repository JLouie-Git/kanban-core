using FluentAssertions;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;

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
            board.Description.Should().Be("Updated Description");
            board.StartDate.Should().Be(startDate);
            board.EndDate.Should().Be(endDate);
            board.UpdatedAt.Should().BeOnOrAfter(beforeUpdate);
        }
    }
}
