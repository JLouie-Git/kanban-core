using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class UpdateBoardHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly UpdateBoardHandler _handler;

        public UpdateBoardHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new UpdateBoardHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldUpdateBoard_WhenRequestIsValid()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", "Description");
            var originalUpdatedAt = DateTime.UtcNow.AddMinutes(-5);
            typeof(Board).GetProperty(nameof(Board.UpdatedAt))!.SetValue(board, originalUpdatedAt);
            var startDate = DateTime.UtcNow.Date.AddDays(1);
            var endDate = DateTime.UtcNow.Date.AddDays(2);
            const uint version = 7;
            var request = new UpdateBoardRequest("  Updated Board  ", "  Updated Description  ", startDate, endDate, version);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Updated Board", board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(project.Id, board.Id, request, CancellationToken.None);

            board.Name.Should().Be("Updated Board");
            board.Description.Should().Be("Updated Description");
            board.StartDate.Should().Be(startDate);
            board.EndDate.Should().Be(endDate);
            board.UpdatedAt.Should().BeAfter(originalUpdatedAt);
            _boardRepository.Verify(x => x.SetOriginalXmin(board, version), Times.Once);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenNameIsMissing(string? name)
        {
            var request = new UpdateBoardRequest(name!, null, null, null, 1);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsNotOwnedOrMissing()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var request = new UpdateBoardRequest("Board", null, null, null, 1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = async () => await _handler.HandleAsync(projectId, boardId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _boardRepository.Verify(x => x.GetByIdForProjectAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();
            var request = new UpdateBoardRequest("Board", null, null, null, 1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = async () => await _handler.HandleAsync(project.Id, Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*inactive*");
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsMissingFromProject()
        {
            var project = new Project("Project", "Description", OwnerId);
            var boardId = Guid.NewGuid();
            var request = new UpdateBoardRequest("Board", null, null, null, 1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, boardId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Board?)null);

            var act = async () => await _handler.HandleAsync(project.Id, boardId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNoFieldsChange()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board", "Description");
            var request = new UpdateBoardRequest("  Board  ", "  Description  ", board.StartDate, board.EndDate, 1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(project.Id, board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*No changes*");
            _boardRepository.Verify(x => x.BoardNameExistsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardNameAlreadyExists()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var request = new UpdateBoardRequest("Existing Board", null, null, null, 1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Existing Board", board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = async () => await _handler.HandleAsync(project.Id, board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldRejectNewBoardStartDateOlderThanOneMonth()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var request = new UpdateBoardRequest(
                "Updated Board",
                null,
                DateTime.UtcNow.Date.AddMonths(-1).AddDays(-1),
                DateTime.UtcNow.Date.AddDays(1),
                1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(project.Id, board.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ArgumentException>()
                .WithMessage("StartDate cannot be more than one month before today.*");
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldAllowUnchangedPastBoardDates()
        {
            var project = new Project("Project", "Description", OwnerId);
            var startDate = DateTime.UtcNow.Date.AddMonths(-2);
            var endDate = DateTime.UtcNow.Date.AddMonths(-2).AddDays(1);
            var board = new Board(project.Id, "Board", "Description", startDate, endDate);
            var request = new UpdateBoardRequest("Updated Board", "Description", startDate, endDate, 1);

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _boardRepository.Setup(x => x.BoardNameExistsAsync(project.Id, "Updated Board", board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(project.Id, board.Id, request, CancellationToken.None);

            board.Name.Should().Be("Updated Board");
            board.StartDate.Should().Be(startDate);
            board.EndDate.Should().Be(endDate);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
