using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Me.ChangePassword;
using Moq;

namespace KanbanCore.Tests.Application.Me
{
    public class ChangeMyPasswordHandlerTests
    {
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserProfileService> _userProfileService;
        private readonly ChangeMyPasswordHandler _handler;

        private readonly string _userId = "User-123";

        public ChangeMyPasswordHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userProfileService = new Mock<IUserProfileService>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new ChangeMyPasswordHandler(_currentUser.Object, _userProfileService.Object);
        }

        [Fact]
        public async Task HandleAsync_Should_Succeed()
        {
            var ct = new CancellationTokenSource().Token;
            var request = new ChangeMyPasswordRequest("current password", "new password");
            _userProfileService.Setup(x => x.ChangeMyPasswordAsync(request, _userId, ct))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(request, ct);

            _userProfileService.Verify(x => x.ChangeMyPasswordAsync(request, _userId, ct), Times.Once);
        }
    }
}
