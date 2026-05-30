using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Admin.Projects.GetAll;
using KanbanCore.Application.Features.Admin.Projects.GetDetails;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.AdminProjects
{
    public class GetProjectDetailsAsAdminHandlerTests
    {
        private const string AdminUserId = "admin-user";
        private readonly Guid _projectId = Guid.NewGuid();

        private readonly Mock<ICurrentUser> _currentUser;
        private readonly Mock<IUserService> _userService;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly GetProjectDetailsAsAdminHandler _handler;

        public GetProjectDetailsAsAdminHandlerTests()
        {
            _currentUser = new Mock<ICurrentUser>();
            _userService = new Mock<IUserService>();
            _projectRepository = new Mock<IProjectRepository>();

            _currentUser.Setup(x => x.UserId).Returns(AdminUserId);

            _handler = new GetProjectDetailsAsAdminHandler(
                _currentUser.Object,
                _userService.Object,
                _projectRepository.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnProjectDetails_WhenRequestorIsActiveAdmin()
        {
            var response = CreateProjectDetails();
            SetupActiveAdmin();
            _projectRepository.Setup(x => x.GetProjectDetailsAsAdminAsync(_projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);

            var result = await _handler.HandleAsync(_projectId, CancellationToken.None);

            result.Should().Be(response);
            _projectRepository.Verify(x => x.GetProjectDetailsAsAdminAsync(_projectId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsNotAdmin()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(_projectId, CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _projectRepository.Verify(x => x.GetProjectDetailsAsAdminAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowForbidden_WhenRequestorIsInactive()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = () => _handler.HandleAsync(_projectId, CancellationToken.None);

            await act.Should().ThrowAsync<ForbiddenException>()
                .WithMessage("Unauthorized access.");
            _userService.Verify(x => x.IsAdminAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _projectRepository.Verify(x => x.GetProjectDetailsAsAdminAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenProjectDoesNotExist()
        {
            SetupActiveAdmin();
            _projectRepository.Setup(x => x.GetProjectDetailsAsAdminAsync(_projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((ProjectDetailsDto?)null);

            var act = () => _handler.HandleAsync(_projectId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Project not found.");
        }

        [Fact]
        public async Task HandleAsync_ShouldValidateProjectId()
        {
            var act = () => _handler.HandleAsync(Guid.Empty, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Project ID is required*");
            _userService.Verify(x => x.IsActiveUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        private void SetupActiveAdmin()
        {
            _userService.Setup(x => x.IsActiveUserAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _userService.Setup(x => x.IsAdminAsync(AdminUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
        }

        private ProjectDetailsDto CreateProjectDetails()
        {
            return new ProjectDetailsDto(
                _projectId,
                "Project",
                "Description",
                "owner-user",
                "owner@test.com",
                "owner",
                "Owner User",
                true,
                true,
                null,
                null,
                DateTime.UtcNow,
                DateTime.UtcNow,
                null,
                2,
                3,
                3);
        }
    }
}
