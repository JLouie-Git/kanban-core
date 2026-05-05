using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Me.GetMyProfile;
using Moq;

namespace KanbanCore.Tests.Application.Me
{
    public class GetMyProfileHandlerTests
    {
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserProfileService> _userProfileService;
        private readonly GetMyProfileHandler _handler;

        private readonly string _userId = "User-123";

        public GetMyProfileHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userProfileService = new Mock<IUserProfileService>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new GetMyProfileHandler(_currentUser.Object, _userProfileService.Object);
        }

        [Fact]
        public async Task HandleAsync_Should_GetUserProfile()
        {
            var ct = new CancellationTokenSource().Token;
            var profile = new GetMyProfileResponse(
                "Unit@test.com",
                "UnitTest",
                "User Profile Test",
                "09123456789",
                "1",
                DateTime.UtcNow,
                DateTime.UtcNow
            );

            _userProfileService.Setup(x => x.GetByIdAsync(_userId, ct))
                .ReturnsAsync(profile);

            var result = await _handler.HandleAsync(ct);

            result.Should().BeEquivalentTo(new GetMyProfileResponse(
                profile.Email,
                profile.UserName,
                profile.DisplayName,
                profile.PhoneNumber,
                profile.ConcurrencyStamp,
                profile.CreatedAt,
                profile.UpdatedAt
            ));

            _userProfileService.Verify(x => x.GetByIdAsync(_userId, ct), Times.Once);
        }
    }
}
