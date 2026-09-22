using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Users.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Common;
using Moq;

namespace KanbanCore.Tests.Application.AdminUsers
{
    public class ReactivateUserHandlerTests
    {
        private const string AdminUserId = "admin-user";
        private const string TargetUserId = "target-user";

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly ReactivateUserHandler _handler;
        private readonly Mock<ISecurityEventWriter> _securityEvents = new();

        public ReactivateUserHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);

            _handler = new ReactivateUserHandler(_currentUser.Object, _userService.Object, _securityEvents.Object);
        }

        [Theory]
        [InlineData(true, SecurityOutcome.Succeeded)]
        [InlineData(false, SecurityOutcome.NoChange)]
        public async Task HandleAsync_ShouldUsePersistedOutcome_WhenTargetWasInitiallyInactive(
            bool accountReactivated, SecurityOutcome outcome)
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, false, false));
            _userService.Setup(x => x.ReactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(accountReactivated);

            await _handler.HandleAsync(TargetUserId, CancellationToken.None);

            _userService.Verify(x => x.ReactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()), Times.Once);
            _securityEvents.Verify(x => x.Write(new SecurityEvent(
                SecurityAction.AccountReactivated, outcome, TargetUserId, AdminUserId)), Times.Once);
            _securityEvents.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetIsAlreadyActive()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));

            var act = () => _handler.HandleAsync(TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("User is already active.");

            _userService.Verify(x => x.ReactivateUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsInactive()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");

            _userService.Verify(x => x.IsAdminAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _userService.Verify(x => x.ReactivateUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
