using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Projects.Reactivate;
using KanbanCore.Application.Features.ProjectMembers.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.AdminProjects
{
    public class ReactivateProjectAsAdminHandlerTests
    {
        private const string AdminUserId = "admin-user";
        private const string OwnerId = "owner-user";

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly ReactivateProjectAsAdminHandler _handler;

        public ReactivateProjectAsAdminHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();
            _projectRepository = new Mock<IProjectRepository>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);

            _handler = new ReactivateProjectAsAdminHandler(
                _currentUser.Object,
                _userService.Object,
                _projectRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateProject_WhenRequestorIsActiveAdmin()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();

            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectOverviewAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, CancellationToken.None);

            project.IsActive.Should().BeTrue();
            project.DeactivatedAt.Should().BeNull();
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateProject_WhenOwnerIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();

            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.GetUserStatusAsync(OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ExistingUserStatusDto(OwnerId, false, false));
            _projectRepository.Setup(x => x.GetProjectOverviewAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, CancellationToken.None);

            project.IsActive.Should().BeTrue();
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            _userService.Verify(x => x.GetUserStatusAsync(OwnerId, It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldSucceedWithoutSave_WhenProjectIsAlreadyActive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var updatedAt = project.UpdatedAt;

            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectOverviewAsync(project.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, CancellationToken.None);

            project.IsActive.Should().BeTrue();
            project.UpdatedAt.Should().Be(updatedAt);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsNotAdmin()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(Guid.NewGuid(), CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _projectRepository.Verify(x => x.GetProjectOverviewAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotFound()
        {
            var projectId = Guid.NewGuid();
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectOverviewAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = () => _handler.HandleAsync(projectId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Project not found.");
            _projectRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
