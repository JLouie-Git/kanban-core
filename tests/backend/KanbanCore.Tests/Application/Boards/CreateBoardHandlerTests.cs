using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards.Create;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class CreateBoardHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly CreateBoardHandler _handler;

        public CreateBoardHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new CreateBoardHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldCreateBoard_WhenRequestIsValid()
        {
            var project = new Project("Project", "Description", OwnerId);
            var request = new CreateBoardRequest("  Sprint Board  ", "  Delivery work  ", null, null);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Sprint Board", It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _boardRepository.Setup(x => x.AddAsync(It.IsAny<Board>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            result.Id.Should().NotBeEmpty();
            result.ProjectId.Should().Be(project.Id);
            result.Name.Should().Be("Sprint Board");
            result.Description.Should().Be("Delivery work");
            _boardRepository.Verify(x => x.AddAsync(
                It.Is<Board>(b => b.ProjectId == project.Id && b.Name == "Sprint Board" && b.Description == "Delivery work"),
                It.IsAny<CancellationToken>()), Times.Once);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenNameIsMissing(string? name)
        {
            var request = new CreateBoardRequest(name!, null, null, null);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotOwnedOrMissing()
        {
            var projectId = Guid.NewGuid();
            var request = new CreateBoardRequest("Board", null, null, null);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = async () => await _handler.HandleAsync(projectId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();
            var request = new CreateBoardRequest("Board", null, null, null);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = async () => await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*inactive*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardNameAlreadyExists()
        {
            var project = new Project("Project", "Description", OwnerId);
            var request = new CreateBoardRequest("BOARD", null, null, null);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "BOARD", It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = async () => await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
            _boardRepository.Verify(x => x.AddAsync(It.IsAny<Board>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldAllowEndDateEarlierTime_WhenCalendarDateIsSame()
        {
            var project = new Project("Project", "Description", OwnerId);
            var date = DateTime.UtcNow.Date.AddDays(2);
            var start = date.AddHours(23);
            var end = date.AddHours(1);
            var request = new CreateBoardRequest("Board", null, start, end);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Board", It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _boardRepository.Setup(x => x.AddAsync(It.IsAny<Board>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            result.StartDate.Should().Be(start);
            result.EndDate.Should().Be(end);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectBoardStartDateOlderThanOneMonth()
        {
            var project = new Project("Project", "Description", OwnerId);
            var request = new CreateBoardRequest(
                "Board",
                null,
                DateTime.UtcNow.Date.AddMonths(-1).AddDays(-1),
                DateTime.UtcNow.Date.AddDays(1));

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Board", It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(project.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("StartDate cannot be more than one month before today.*");
            _boardRepository.Verify(x => x.AddAsync(It.IsAny<Board>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
