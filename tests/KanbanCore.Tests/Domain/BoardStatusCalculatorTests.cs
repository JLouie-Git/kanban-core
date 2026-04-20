using FluentAssertions;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.Services;

namespace KanbanCore.Tests.Domain
{
    public class BoardStatusCalculatorTests
    {
        private static readonly DateTime Today = new(2026, 4, 20);

        [Theory]
        [MemberData(nameof(StatusCases))]
        public void Calculate_ShouldReturnExpectedStatus(
            DateTime? startDate,
            DateTime? endDate,
            BoardStatus expected)
        {
            var result = BoardStatusCalculator.Calculate(startDate, endDate, Today);

            result.Should().Be(expected);
        }

        public static TheoryData<DateTime?, DateTime?, BoardStatus> StatusCases()
        {
            return new TheoryData<DateTime?, DateTime?, BoardStatus>
            {
                { null, null, BoardStatus.Pending },
                { Today.AddDays(1), null, BoardStatus.Pending },
                { Today, null, BoardStatus.Ongoing },
                { Today.AddDays(-1), Today.AddDays(1), BoardStatus.Ongoing },
                { Today.AddDays(-1), Today, BoardStatus.Ongoing },
                { Today, Today, BoardStatus.Ongoing },
                { Today.AddDays(-2), Today.AddDays(-1), BoardStatus.Overdue }
            };
        }
    }
}
