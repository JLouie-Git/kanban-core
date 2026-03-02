using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects.GetMine
{
    public class GetMyProjectHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetMyProjectHandler _handler;

        private readonly string _userId = "User-123";

        public GetMyProjectHandlerTests()
        {
            _repository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new GetMyProjectHandler(_repository.Object, _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldGetProjects()
        {
            var projects = new List<Project> {
                new Project("Project A", "Description A", _userId),
                new Project("Project B", "Description B", _userId)
            };

            _repository.Setup(x => x.GetMyProjectReadOnlyAsync(_userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(projects);

            var result = await _handler.HandleAsync(CancellationToken.None);

            result.Should().HaveCount(2);

            result[0].Should().BeEquivalentTo(new GetMyProjectResponse(
                projects[0].Id,
                projects[0].Name,
                projects[0].Description,
                projects[0].IsActive
            ));

            result[1].Should().BeEquivalentTo(new GetMyProjectResponse(
                projects[1].Id,
                projects[1].Name,
                projects[1].Description,
                projects[1].IsActive
            ));

            _repository.Verify(x => x.GetMyProjectReadOnlyAsync(_userId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldGetNoProjects()
        {
            _repository.Setup(x => x.GetMyProjectReadOnlyAsync(_userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<Project>());

            var result = await _handler.HandleAsync(CancellationToken.None);

            result.Should().BeEmpty();

            _repository.Verify(x => x.GetMyProjectReadOnlyAsync(_userId, It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}