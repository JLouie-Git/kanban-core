using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Users.Deactivate;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.AdminUsers
{
    public class DeactivateUserHandlerTests
    {
        private const string AdminUserId = "admin-user";
        private const string TargetUserId = "target-user";

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly DeactivateUserHandler _handler;

        public DeactivateUserHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();
            _projectRepository = new Mock<IProjectRepository>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);
            _projectRepository.Setup(x => x.GetActiveProjectsOwnedByUserAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ActiveOwnedProjectDto>());

            _handler = new DeactivateUserHandler(
                _currentUser.Object,
                _userService.Object,
                _projectRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivateUser_WhenTargetIsActive()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            _userService.Setup(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(TargetUserId, CancellationToken.None);

            _userService.Verify(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenTargetOwnsActiveProjects()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, false));
            var projectId = Guid.NewGuid();
            _projectRepository.Setup(x => x.GetActiveProjectsOwnedByUserAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new[] { new ActiveOwnedProjectDto(projectId, "Owned Active Project") });

            var act = () => _handler.HandleAsync(TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage($"*Transfer ownership first*Owned Active Project*{projectId}*");

            _userService.Verify(x => x.DeactivateUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenTargetIsLastActiveAdmin()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, true, true));
            _userService.Setup(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Cannot deactivate the last active admin."));

            var act = () => _handler.HandleAsync(TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Cannot deactivate the last active admin.");

            _userService.Verify(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldCallDeactivateUser_WhenTargetIsAlreadyInactive()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(TargetUserId, false, false));
            _userService.Setup(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("User is already inactive."));

            var act = () => _handler.HandleAsync(TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("User is already inactive.");

            _projectRepository.Verify(x => x.GetActiveProjectsOwnedByUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _userService.Verify(x => x.DeactivateUserAsync(TargetUserId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenRequestorDeactivatesSelf()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = () => _handler.HandleAsync(AdminUserId, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Cannot deactivate self,*");

            _userService.Verify(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()), Times.Once);
            _userService.Verify(x => x.DeactivateUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenRequestorIsNotAdmin()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(TargetUserId, CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");

            _userService.Verify(x => x.GetUserStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _userService.Verify(x => x.DeactivateUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenNonAdminTargetsSelf()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(AdminUserId, CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");

            _userService.Verify(x => x.GetUserStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _userService.Verify(x => x.DeactivateUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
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
            _userService.Verify(x => x.GetUserStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
