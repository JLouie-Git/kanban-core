using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards.Reactivate;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class ReactivateBoardHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly ReactivateBoardHandler _handler;

        public ReactivateBoardHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new ReactivateBoardHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object,
                Mock.Of<IActivityRecorder>(),
                new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldReactivateBoard_WhenRequestorOwnsActiveProjectAndBoardIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            board.Deactivate();
            var deactivatedAt = board.DeactivatedAt;
            var updatedAt = DateTime.UtcNow.AddDays(-1);
            typeof(Board).GetProperty(nameof(Board.UpdatedAt))!.SetValue(board, updatedAt);
            const uint version = 7;

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _boardRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            deactivatedAt.Should().NotBeNull();

            await _handler.HandleAsync(project.Id, board.Id, version, CancellationToken.None);

            board.IsActive.Should().BeTrue();
            board.DeactivatedAt.Should().BeNull();
            board.UpdatedAt.Should().BeAfter(updatedAt);
            _boardRepository.Verify(x => x.SetOriginalXmin(board, version), Times.Once);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenProjectIsNotOwnedOrMissing()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(projectId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Project?)null);

            var act = async () => await _handler.HandleAsync(projectId, boardId, 1, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _boardRepository.Verify(x => x.GetByIdForProjectAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);

            var act = async () => await _handler.HandleAsync(project.Id, Guid.NewGuid(), 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*inactive*");
            _boardRepository.Verify(x => x.GetByIdForProjectAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenBoardIsMissingFromProject()
        {
            var project = new Project("Project", "Description", OwnerId);
            var boardId = Guid.NewGuid();

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, boardId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Board?)null);

            var act = async () => await _handler.HandleAsync(project.Id, boardId, 1, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenBoardIsActive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var updatedAt = board.UpdatedAt;

            _projectRepository.Setup(x => x.GetByIdForOwnedProjectAsync(project.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(project);
            _boardRepository.Setup(x => x.GetByIdForProjectAsync(project.Id, board.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(project.Id, board.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*active*");
            board.IsActive.Should().BeTrue();
            board.DeactivatedAt.Should().BeNull();
            board.UpdatedAt.Should().Be(updatedAt);
            _boardRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Board>(), It.IsAny<uint>()), Times.Never);
            _boardRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
