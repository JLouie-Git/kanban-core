using FluentAssertions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Tests.Application.Common
{
    public class PaginationValidatorTests
    {
        [Theory]
        [InlineData(1, 1)]
        [InlineData(1, 100)]
        [InlineData(int.MaxValue, 100)]
        public void Validate_ShouldAcceptValidBoundaries(int page, int pageSize)
        {
            var request = new PaginationRequest(page, pageSize);

            var act = () => PaginationValidator.Validate(request);

            act.Should().NotThrow();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void Validate_ShouldRejectInvalidPageBeforePageSize(int page)
        {
            var request = new PaginationRequest(page, PageSize: 0);

            var act = () => PaginationValidator.Validate(request);

            var exception = act.Should().Throw<ArgumentOutOfRangeException>().Which;
            exception.ParamName.Should().Be("Page");
            exception.Message.Should().StartWith("Page must be greater than or equal to 1.");
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(101)]
        public void Validate_ShouldRejectPageSizeOutsideLimits(int pageSize)
        {
            var request = new PaginationRequest(Page: 1, PageSize: pageSize);

            var act = () => PaginationValidator.Validate(request);

            var exception = act.Should().Throw<ArgumentOutOfRangeException>().Which;
            exception.ParamName.Should().Be("PageSize");
            exception.Message.Should().StartWith("PageSize must be between 1 and 100.");
        }
    }
}
