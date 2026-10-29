using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Reactivate;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class ReactivateProjectHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<IProjectMemberRepository> _projectMemberRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly ReactivateProjectHandler _handler;

        private readonly string _userId = "User-123";
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";

        public ReactivateProjectHandlerTests()
        {
            _repository = new Mock<IProjectRepository>();
            _projectMemberRepository = new Mock<IProjectMemberRepository>();
            _currentUser = new Mock<ICurrentUser>();
            _projectMemberRepository
                .Setup(x => x.ReactivateProjectWithMemberLimitAsync(
                    It.IsAny<Project>(),
                    It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()))
                .Callback<Project, CancellationToken, Action<Project>, Guid?>((project, _, recordActivity, _) =>
                {
                    project.Activate();
                    recordActivity(project);
                })
                .ReturnsAsync(true);

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new ReactivateProjectHandler(
                _repository.Object,
                _projectMemberRepository.Object,
                _currentUser.Object,
                Mock.Of<IActivityRecorder>());
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateProject()
        {
            var project = new Project(_projectName, _projectDescription, _userId);
            project.Deactivate();

            var updatedAt = project.UpdatedAt;
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            project.DeactivatedAt.Should().NotBeNull();

            await _handler.HandleAsync(project.Id, version, CancellationToken.None);

            project.IsActive.Should().BeTrue();
            project.DeactivatedAt.Should().BeNull();
            project.UpdatedAt.Should().BeOnOrAfter(updatedAt);

            _repository.Verify(x => x.SetOriginalXmin(project, version), Times.Once);
            _projectMemberRepository.Verify(x => x.ReactivateProjectWithMemberLimitAsync(
                project,
                It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldSucceedWithoutSave_WhenProjectIsAlreadyActive()
        {
            var project = new Project(_projectName, _projectDescription, _userId);
            var updatedAt = project.UpdatedAt;
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, version, CancellationToken.None);

            project.IsActive.Should().BeTrue();
            project.DeactivatedAt.Should().BeNull();
            project.UpdatedAt.Should().Be(updatedAt);
            _repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            _projectMemberRepository.Verify(x => x.ReactivateProjectWithMemberLimitAsync(
                It.IsAny<Project>(),
                It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotFound()
        {
            var projectId = Guid.NewGuid();
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(projectId, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            Func<Task> act = () => _handler.HandleAsync(projectId, version, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");

            _repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            _projectMemberRepository.Verify(x => x.ReactivateProjectWithMemberLimitAsync(
                It.IsAny<Project>(),
                It.IsAny<CancellationToken>(), It.IsAny<Action<Project>>(), It.IsAny<Guid?>()), Times.Never);
        }
    }
}
