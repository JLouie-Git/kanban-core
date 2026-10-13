using FluentAssertions;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Tests.Domain
{
    public class DateRangeValidationTests
    {
        [Theory]
        [InlineData(false, DateTimeKind.Utc)]
        [InlineData(false, DateTimeKind.Local)]
        [InlineData(true, DateTimeKind.Utc)]
        [InlineData(true, DateTimeKind.Local)]
        public void Constructor_ShouldRequireStartDateBeforeValidatingEndDateKind(
            bool isBoard,
            DateTimeKind endDateKind)
        {
            var endDate = new DateTime(2026, 10, 11, 12, 0, 0, endDateKind);

            var act = () => ValidateDateRange(isBoard, null, endDate);

            act.Should().Throw<ArgumentException>().WithMessage("StartDate cannot be empty.");
        }

        [Theory]
        [InlineData(false, DateTimeKind.Local)]
        [InlineData(false, DateTimeKind.Unspecified)]
        [InlineData(true, DateTimeKind.Local)]
        [InlineData(true, DateTimeKind.Unspecified)]
        public void Constructor_ShouldValidateStartDateKindBeforeEndDateKind(
            bool isBoard,
            DateTimeKind startDateKind)
        {
            var startDate = new DateTime(2026, 10, 11, 12, 0, 0, startDateKind);
            var endDate = new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Unspecified);

            var act = () => ValidateDateRange(isBoard, startDate, endDate);

            act.Should().Throw<ArgumentException>().WithMessage("StartDate must be UTC.");
        }

        [Theory]
        [InlineData(false, DateTimeKind.Local)]
        [InlineData(false, DateTimeKind.Unspecified)]
        [InlineData(true, DateTimeKind.Local)]
        [InlineData(true, DateTimeKind.Unspecified)]
        public void Constructor_ShouldValidateEndDateKindBeforeRangeOrdering(
            bool isBoard,
            DateTimeKind endDateKind)
        {
            var startDate = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
            var endDate = new DateTime(2026, 10, 10, 12, 0, 0, endDateKind);

            var act = () => ValidateDateRange(isBoard, startDate, endDate);

            act.Should().Throw<ArgumentException>().WithMessage("EndDate must be UTC.");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Constructor_ShouldRejectEndDateOnEarlierUtcDate(bool isBoard)
        {
            var startDate = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

            var act = () => ValidateDateRange(isBoard, startDate, startDate.AddDays(-1));

            act.Should().Throw<ArgumentException>().WithMessage("EndDate cannot be earlier than StartDate.");
        }

        [Fact]
        public void ProjectConstructor_ShouldRejectEarlierTimeOnSameUtcDate()
        {
            var startDate = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

            var act = () => ValidateDateRange(false, startDate, startDate.AddHours(-1));

            act.Should().Throw<ArgumentException>().WithMessage("EndDate cannot be earlier than StartDate.");
        }

        [Fact]
        public void BoardConstructor_ShouldAcceptEarlierTimeOnSameUtcDate()
        {
            var startDate = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

            var act = () => ValidateDateRange(true, startDate, startDate.AddHours(-1));

            act.Should().NotThrow();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Constructor_ShouldAcceptOptionalDatesAndOrderedUtcRanges(bool isBoard)
        {
            var startDate = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

            var act = () =>
            {
                ValidateDateRange(isBoard, null, null);
                ValidateDateRange(isBoard, startDate, null);
                ValidateDateRange(isBoard, startDate, startDate);
                ValidateDateRange(isBoard, startDate, startDate.AddDays(1));
            };

            act.Should().NotThrow();
        }

        private static void ValidateDateRange(bool isBoard, DateTime? startDate, DateTime? endDate)
        {
            if (isBoard)
            {
                _ = new Board(Guid.NewGuid(), "Test Board", startDate: startDate, endDate: endDate);
            }
            else
            {
                _ = new Project("Test Project", "Test Description", "owner-id", startDate, endDate);
            }
        }
    }
}
