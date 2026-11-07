using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Deactivate;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class DeactivateProjectHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly DeactivateProjectHandler _handler;

        private readonly string _userId = "User-123";
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";

        public DeactivateProjectHandlerTests()
        {
            _repository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new DeactivateProjectHandler(_repository.Object, _currentUser.Object,
                Mock.Of<IActivityRecorder>(), new KanbanCore.Tests.Common.TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldDeactivateProject()
        {
            var project = new Project(_projectName, _projectDescription, _userId);
            var deactivatedAt = project.DeactivatedAt;
            var updatedAt = project.UpdatedAt;
            
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            project.DeactivatedAt.Should().BeNull();

            await _handler.HandleAsync(project.Id, version, CancellationToken.None);

            project.IsActive.Should().BeFalse();
            project.Members.Single(m => m.UserId == _userId).IsActive.Should().BeTrue();

            project.DeactivatedAt.Should().NotBeNull();
            project.DeactivatedAt.Should().BeOnOrAfter(deactivatedAt ?? DateTime.MinValue);

            project.UpdatedAt.Should().BeOnOrAfter(updatedAt);

            _repository.Verify(x => x.SetOriginalXmin(project, version), Times.Once);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldSucceedWithoutSave_WhenProjectIsAlreadyInactive()
        {
            var project = new Project(_projectName, _projectDescription, _userId);
            project.Deactivate();
            var deactivatedAt = project.DeactivatedAt;
            var updatedAt = project.UpdatedAt;
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            await _handler.HandleAsync(project.Id, version, CancellationToken.None);

            project.IsActive.Should().BeFalse();
            project.DeactivatedAt.Should().Be(deactivatedAt);
            project.UpdatedAt.Should().Be(updatedAt);
            _repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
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
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
