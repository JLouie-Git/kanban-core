using FluentAssertions;
using KanbanCore.Application.Common.Validations;

namespace KanbanCore.Tests.Application.Common
{
    public class ValidationHelperTests
    {
        [Theory]
        [InlineData("boardId", "Board")]
        [InlineData("projectId", "Project")]
        [InlineData("taskId", "Task")]
        [InlineData("columnId", "Column")]
        [InlineData("statusId", "Status")]
        [InlineData("TargetColumnId", "Target column")]
        public void EnsureIdProvided_WhenEmpty_PreservesErrorMessageAndParameterName(string parameterName, string resourceName)
        {
            var validate = () => ValidationHelper.EnsureIdProvided(Guid.Empty, parameterName, resourceName);

            validate.Should().ThrowExactly<ArgumentException>()
                .WithParameterName(parameterName)
                .WithMessage($"{resourceName} ID is required.*");
        }

        [Fact]
        public void EnsureIdProvided_WhenNonEmpty_AllowsId()
        {
            var validate = () => ValidationHelper.EnsureIdProvided(Guid.NewGuid(), "boardId", "Board");

            validate.Should().NotThrow();
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("123456", false)]
        [InlineData("1234567", true)]
        [InlineData("123456789012345", true)]
        [InlineData("1234567890123456", false)]
        [InlineData("+123 456-7890", true)]
        [InlineData("12+34567", false)]
        [InlineData("++1234567", false)]
        [InlineData("123456a", false)]
        [InlineData("１２３４５６７", false)]
        public void IsValidPhoneNumber_ShouldPreserveDigitLimitsAndAllowedCharacters(string? phone, bool expected)
        {
            ValidationHelper.IsValidPhoneNumber(phone!).Should().Be(expected);
        }

        [Theory]
        [InlineData(2, false)]
        [InlineData(3, true)]
        [InlineData(32, true)]
        [InlineData(33, false)]
        public void IsValidUsername_ShouldPreserveLengthLimits(int length, bool expected)
        {
            var username = new string('a', length);

            ValidationHelper.IsValidUsername(username).Should().Be(expected);
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("User-123._", true)]
        [InlineData("user name", false)]
        [InlineData("user@name", false)]
        [InlineData("mañana", false)]
        public void IsValidUsername_ShouldPreserveAllowedCharacters(string? username, bool expected)
        {
            ValidationHelper.IsValidUsername(username).Should().Be(expected);
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("user@example.com", true)]
        [InlineData("invalid", false)]
        [InlineData("User <user@example.com>", false)]
        [InlineData(" user@example.com ", false)]
        public void IsValidEmail_ShouldRequireUnmodifiedEmailAddress(string? email, bool expected)
        {
            ValidationHelper.IsValidEmail(email!).Should().Be(expected);
        }
    }
}
