using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses.Delete;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class DeleteStatusHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IStatusRepository> _statusRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly DeleteStatusHandler _handler;

        public DeleteStatusHandlerTests()
        {
            _statusRepository = new Mock<IStatusRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new DeleteStatusHandler(_statusRepository.Object, _currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldDeleteStatus_WhenUnused()
        {
            var (_, board, status) = CreateOwnedStatus();
            const uint version = 7;

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            _statusRepository.Setup(x => x.StatusHasTasksAsync(board.Id, status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(board.Id, status.Id, version, CancellationToken.None);

            _statusRepository.Verify(x => x.Remove(status), Times.Once);
            _statusRepository.Verify(x => x.SetOriginalXmin(status, version), Times.Once);
            _statusRepository.Verify(x => x.SaveChangesAsync(CancellationToken.None), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusIsUsedByTasks()
        {
            var (_, board, status) = CreateOwnedStatus();

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            _statusRepository.Setup(x => x.StatusHasTasksAsync(board.Id, status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*used by tasks*");
            _statusRepository.Verify(x => x.Remove(It.IsAny<Status>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldPropagateConcurrencyException_WhenDeleteConflicts()
        {
            var (_, board, status) = CreateOwnedStatus();
            const uint version = 99;

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            _statusRepository.Setup(x => x.StatusHasTasksAsync(board.Id, status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConcurrencyException("Status was modified by another user."));

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, version, CancellationToken.None);

            await act.Should().ThrowAsync<ConcurrencyException>()
                .WithMessage("*modified by another user*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusIsNotOwnedOrMissing()
        {
            var statusId = Guid.NewGuid();

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(statusId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Status?)null);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), statusId, 1, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _statusRepository.Verify(x => x.Remove(It.IsAny<Status>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusDoesNotBelongToBoard()
        {
            var (_, _, status) = CreateOwnedStatus();

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), status.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _statusRepository.Verify(x => x.StatusHasTasksAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var (project, board, status) = CreateOwnedStatus();
            project.Deactivate();

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _statusRepository.Verify(x => x.Remove(It.IsAny<Status>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var (_, board, status) = CreateOwnedStatus();
            board.Deactivate();

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, 1, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _statusRepository.Verify(x => x.Remove(It.IsAny<Status>()), Times.Never);
        }

        private static (Project Project, Board Board, Status Status) CreateOwnedStatus()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");
            status.SetActiveState(false);

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Status).GetProperty(nameof(Status.Board))!.SetValue(status, board);

            return (project, board, status);
        }
    }
}
