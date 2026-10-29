using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class UpdateProjectHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly UpdateProjectHandler _handler;

        private readonly string _userId = "User-123";
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";

        public UpdateProjectHandlerTests() 
        {
            _repository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new UpdateProjectHandler(_repository.Object, _currentUser.Object,
                Mock.Of<IActivityRecorder>(), new KanbanCore.Tests.Common.TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldUpdateProject() 
        {
            var project = new Project(_projectName, _projectDescription, _userId);
            const int version = 1;

            var updatedName = "Updated Project Name";
            var updatedDescription = "Updated Project Description";
            var updatedStartDate = DateTime.UtcNow;
            var updatedEndDate = DateTime.UtcNow.AddDays(1);

            _repository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var request = new UpdateProjectRequest (
                Name : updatedName,
                Description : updatedDescription,
                StartDate : updatedStartDate,
                EndDate : updatedEndDate,
                Version : version
            );

            await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            project.Name.Should().Be(updatedName);
            project.Description.Should().Be(updatedDescription);
            project.StartDate.Should().Be(updatedStartDate.AddTicks(-(updatedStartDate.Ticks % TimeSpan.TicksPerMicrosecond)));
            project.EndDate.Should().Be(updatedEndDate.AddTicks(-(updatedEndDate.Ticks % TimeSpan.TicksPerMicrosecond)));

            _repository.Verify(x => x.SetOriginalXmin(project, version), Times.Once);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()));
        }

        [Fact]
        public async Task HandleAsync_ShouldTrim_Inputs()
        {
            var project = new Project(_projectName, _projectDescription, _userId);
            const int version = 1;

            var updatedName = "   Updated Project Name   ";
            var updatedDescription = "   Updated Project Description   ";
            var updatedStartDate = DateTime.UtcNow;
            var updatedEndDate = DateTime.UtcNow.AddDays(1);

            _repository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var request = new UpdateProjectRequest(
                Name: updatedName,
                Description: updatedDescription,
                StartDate: updatedStartDate,
                EndDate: updatedEndDate,
                Version: version
            );

            await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            project.Name.Should().Be(updatedName.Trim());
            project.Description.Should().Be(updatedDescription.Trim());
            project.StartDate.Should().Be(updatedStartDate.AddTicks(-(updatedStartDate.Ticks % TimeSpan.TicksPerMicrosecond)));
            project.EndDate.Should().Be(updatedEndDate.AddTicks(-(updatedEndDate.Ticks % TimeSpan.TicksPerMicrosecond)));

            _repository.Verify(x => x.SetOriginalXmin(project, version), Times.Once);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()));
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNoFieldsChange()
        {
            var startDate = DateTime.UtcNow.Date.AddDays(1);
            var endDate = DateTime.UtcNow.Date.AddDays(2);
            var project = new Project(_projectName, _projectDescription, _userId, startDate, endDate);
            var originalUpdatedAt = project.UpdatedAt;
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var request = new UpdateProjectRequest(
                Name: $"  {_projectName}  ",
                Description: $"  {_projectDescription}  ",
                StartDate: startDate,
                EndDate: endDate,
                Version: version
            );

            var act = () => _handler.HandleAsync(project.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("No changes detected.");

            project.UpdatedAt.Should().Be(originalUpdatedAt);
            _repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactiveEvenIfNoFieldsChange()
        {
            var startDate = DateTime.UtcNow.Date.AddDays(1);
            var endDate = DateTime.UtcNow.Date.AddDays(2);
            var project = new Project(_projectName, _projectDescription, _userId, startDate, endDate);
            project.Deactivate();
            var originalUpdatedAt = project.UpdatedAt;
            const uint version = 1;

            _repository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var request = new UpdateProjectRequest(
                Name: $"  {_projectName}  ",
                Description: $"  {_projectDescription}  ",
                StartDate: startDate,
                EndDate: endDate,
                Version: version
            );

            var act = () => _handler.HandleAsync(project.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            project.UpdatedAt.Should().Be(originalUpdatedAt);
            _repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotFound()
        {
            var projectId = Guid.NewGuid();
            const uint version = 1;

            var updatedName = "Updated Project Name";
            var updatedDescription = "Updated Project Description";
            var updatedStartDate = DateTime.UtcNow;
            var updatedEndDate = DateTime.UtcNow.AddDays(1);

            _repository.Setup(x => x.GetByIdForOwnedProjectAsync(projectId, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var request = new UpdateProjectRequest(
                Name: updatedName,
                Description: updatedDescription,
                StartDate: updatedStartDate,
                EndDate: updatedEndDate,
                Version: version
            );

            Func<Task> act = () => _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");

            _repository.Verify(x => x.SetOriginalXmin(It.IsAny<Project>(), It.IsAny<uint>()), Times.Never);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
