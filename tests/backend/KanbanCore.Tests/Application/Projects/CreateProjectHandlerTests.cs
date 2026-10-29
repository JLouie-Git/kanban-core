using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Projects
{
    public class CreateProjectHandlerTests
    {
        private readonly Mock<IProjectRepository> _repository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly CreateProjectHandler _handler;

        private readonly string _userId = "User-123";
        private readonly string _projectName = "Test Project";
        private readonly string _projectDescription = "Test Description";

        public CreateProjectHandlerTests() { 
            _repository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(_userId);

            _handler = new CreateProjectHandler(_repository.Object, _currentUser.Object,
                Mock.Of<IActivityRecorder>(), new KanbanCore.Tests.Common.TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldCreateProject_WhenNameAndDescriptionAreValid()
        {
            _repository.Setup(x => x.ProjectNameExistsForOwnerAsync(_userId, _projectName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _repository.Setup(x => x.AddAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var request = new CreateProjectRequest(_projectName, _projectDescription);
            var result = await _handler.HandleAsync(request, CancellationToken.None);

            result.Should().NotBeNull();
            result.Id.Should().NotBe(Guid.Empty);
            result.Name.Should().Be(_projectName);
            result.Description.Should().Be(_projectDescription);

            _repository.Verify(x => x.AddAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Once);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldCreateProject_WithOptionalUtcDates()
        {
            var startDate = new DateTime(2026, 5, 15, 0, 0, 0, DateTimeKind.Utc);
            var endDate = startDate.AddDays(14);

            _repository.Setup(x => x.ProjectNameExistsForOwnerAsync(_userId, _projectName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _repository.Setup(x => x.AddAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var request = new CreateProjectRequest(
                _projectName,
                _projectDescription,
                startDate,
                endDate);

            await _handler.HandleAsync(request, CancellationToken.None);

            _repository.Verify(x => x.AddAsync(
                It.Is<Project>(project =>
                    project.StartDate == startDate &&
                    project.EndDate == endDate),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectNameIsBlank()
        {
            var request = new CreateProjectRequest("   ", _projectDescription);
            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectDescriptionIsBlank()
        {
            var request = new CreateProjectRequest(_projectName, "   ");
            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectNameExists()
        {
            _repository.Setup(x => x.ProjectNameExistsForOwnerAsync(_userId, _projectName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var request = new CreateProjectRequest(_projectName, _projectDescription);
            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*exists*");

            _repository.Verify(x => x.AddAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStartDateIsNotUtc()
        {
            var request = new CreateProjectRequest(
                _projectName,
                _projectDescription,
                DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Local),
                null);

            Func<Task> act = () => _handler.HandleAsync(request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*StartDate must be UTC*");
        }

        [Fact]
        public async Task HandleAsync_ShouldTrim_Inputs()
        {
            var projectName = "   Test Project   ";
            var projectDescription = "   Test Description   ";

            _repository.Setup(x => x.ProjectNameExistsForOwnerAsync(_userId, projectName, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _repository.Setup(x => x.AddAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var request = new CreateProjectRequest(projectName, projectDescription);
            var result = await _handler.HandleAsync(request, CancellationToken.None);

            result.Should().NotBeNull();
            result.Id.Should().NotBe(Guid.Empty);
            result.Name.Should().Be(projectName.Trim());
            result.Description.Should().Be(projectDescription.Trim());

            _repository.Verify(x => x.AddAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Once);
            _repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
