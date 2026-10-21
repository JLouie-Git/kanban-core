using KanbanCore.Application.Features.ProjectMembers.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.ProjectMembers
{
    public class ProjectAccessServiceTests
    {
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly ProjectAccessService _service;

        private const string OwnerId = "owner-user";

        public ProjectAccessServiceTests()
        {
            _projectRepository = new Mock<IProjectRepository>();
            _service = new ProjectAccessService(_projectRepository.Object);
        }

        [Fact]
        public async Task GetActiveOwnedProjectWithMembersAsync_ShouldReturnProject_WhenOwnedAndActive()
        {
            var project = new Project("Project", "Description", OwnerId);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var result = await _service.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, CancellationToken.None);

            result.Should().BeSameAs(project);
        }

        [Fact]
        public async Task GetActiveOwnedProjectWithMembersAsync_ShouldThrowNotFound_WhenProjectDoesNotExist()
        {
            var projectId = Guid.NewGuid();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = () => _service.GetActiveOwnedProjectWithMembersAsync(projectId, OwnerId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*Project not found*");
        }

        [Fact]
        public async Task GetActiveOwnedProjectWithMembersAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectWithMembersAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = () => _service.GetActiveOwnedProjectWithMembersAsync(project.Id, OwnerId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");
        }
    }
}
