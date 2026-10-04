using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Me.Update;
using Moq;

namespace KanbanCore.Tests.Application.Me
{
    public class UpdateMyProfileHandlerTests
    {
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserProfileService> _userProfileService;
        private readonly UpdateMyProfileHandler _handler;

        private readonly string _userId = "User-123";

        public UpdateMyProfileHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userProfileService = new Mock<IUserProfileService>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new UpdateMyProfileHandler(_currentUser.Object, _userProfileService.Object);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenEmailIsNullOrWhitespace(string email)
        {
            var request = new UpdateMyProfileRequest(
                email, 
                "username",
                "display name",
                "1234567890",
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("test")]
        [InlineData("test@")]
        [InlineData("test@domain..com")]
        [InlineData("@domain.com")]
        [InlineData("test space@domain.com")]
        [InlineData("test@@domain.com")]
        [InlineData("John Doe <test@domain.com>")]
        public async Task HandleAsync_ShouldThrow_WhenEmailIsInvalid(string email)
        {
            var request = new UpdateMyProfileRequest(
                email,
                "username",
                "display name",
                "1234567890",
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Invalid email format*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenUsernameIsNullOrWhitespace(string username)
        {
            var request = new UpdateMyProfileRequest(
                "test@test.com",
                username,
                "display name",
                "1234567890",
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("ab")]
        [InlineData("123456789012345678901234567890123")] // 33 chars
        [InlineData("user name")]     // space
        [InlineData("user@name")]     // @
        [InlineData("user#name")]     // #
        [InlineData("user$name")]     // $
        [InlineData("user!name")]     // !
        [InlineData("user,name")]     // comma
        [InlineData("ユーザー")]
        [InlineData("username😀")]
        public async Task HandleAsync_ShouldThrow_WhenUsernameIsInvalid(string username)
        {
            var request = new UpdateMyProfileRequest(
                "test@test.com",
                username,
                "display name",
                "1234567890",
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Invalid username*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenDisplayNameIsNullOrWhitespace(string displayName)
        {
            var request = new UpdateMyProfileRequest(
                "test@test.com",
                "username",
                displayName,
                "1234567890",
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        public async Task HandleAsync_ShouldThrow_WhenPhoneNumberIsNullOrWhitespace(string phoneNumber)
        {
            var request = new UpdateMyProfileRequest(
                "test@test.com",
                "username",
                "display Name",
                phoneNumber,
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("abc1234567")]
        [InlineData("123-456A")]
        [InlineData("(123)4567890")]
        [InlineData("123.456.7890")]
        [InlineData("123/456/7890")]
        [InlineData("123+4567890")]
        [InlineData("++1234567")]
        [InlineData("+123+4567")]
        [InlineData("123456")]
        [InlineData("+12 34")]
        [InlineData("1234567890123456")]        // 16 digits
        [InlineData("+123 456 789 012 3456")]   // >15 digits even with spaces
        public async Task HandleAsync_ShouldThrow_WhenPhoneNumberIsInvalid(string phoneNumber)
        {
            var request = new UpdateMyProfileRequest(
                "test@test.com",
                "username",
                "display Name",
                phoneNumber,
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Invalid phone number*");

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_Should_UpdateUserProfile()
        {
            var request = new UpdateMyProfileRequest(
                "test@test.com",
                "username",
                "display Name",
                "09123456789",
                "some stamp"
            );

            _userProfileService.Setup(x => x.UpdateProfileByIdAsync(request, _userId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(request, CancellationToken.None);

            _userProfileService.Verify(x => x.UpdateProfileByIdAsync(It.IsAny<UpdateMyProfileRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
