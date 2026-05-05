using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.GetDetails;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class GetProjectDetailsHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetProjectDetailsHandler _handler;

        private readonly string _userId = "User-123";
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";

        public GetProjectDetailsHandlerTests()
        {
            _repository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new GetProjectDetailsHandler(_repository.Object, _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldGetProject()
        {
            var project = new Project(_projectName, _projectDescription, _userId);

            _repository.Setup(x => x.GetProjectOverviewForUserAsync(project.Id, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var result = await _handler.HandleAsync(project.Id, CancellationToken.None);

            result.Should().BeEquivalentTo(new GetProjectDetailsResponse(
                project.Name,
                project.Description,
                project.IsActive,
                project.StartDate,
                project.EndDate,
                project.CreatedAt,
                project.UpdatedAt,
                project.DeactivatedAt,
                project.Version
            ));

            _repository.Verify(x => x.GetProjectOverviewForUserAsync(project.Id, _userId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldGetProject_ForInactiveFormerMember()
        {
            const string formerMemberId = "Former-User";
            var project = new Project(_projectName, _projectDescription, "Owner-User");
            project.AddMember(formerMemberId);
            project.RemoveMember(formerMemberId);

            _currentUser.Setup(x => x.UserId).Returns(formerMemberId);
            _repository.Setup(x => x.GetProjectOverviewForUserAsync(project.Id, formerMemberId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var result = await _handler.HandleAsync(project.Id, CancellationToken.None);

            result.Should().BeEquivalentTo(new GetProjectDetailsResponse(
                project.Name,
                project.Description,
                project.IsActive,
                project.StartDate,
                project.EndDate,
                project.CreatedAt,
                project.UpdatedAt,
                project.DeactivatedAt,
                project.Version
            ));

            _repository.Verify(x => x.GetProjectOverviewForUserAsync(project.Id, formerMemberId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotFound()
        {
            var projectId = Guid.NewGuid();

            _repository.Setup(x => x.GetProjectOverviewForUserAsync(projectId, _userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);
            
            Func<Task> act = () => _handler.HandleAsync(projectId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");

            _repository.Verify(x => x.GetProjectOverviewForUserAsync(projectId, _userId, It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
