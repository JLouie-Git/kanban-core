using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses.Update;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class UpdateStatusHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IStatusRepository> _statusRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly UpdateStatusHandler _handler;

        public UpdateStatusHandlerTests()
        {
            _statusRepository = new Mock<IStatusRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new UpdateStatusHandler(_statusRepository.Object, _currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<ITaskRepository>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldUpdateStatus_WhenRequestIsValid()
        {
            var (_, board, status) = CreateOwnedStatus();
            const uint version = 9;
            var request = new UpdateStatusRequest("  Ready  ", version);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            _statusRepository.Setup(x => x.StatusNameExistsAsync(board.Id, "Ready", status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            _statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await _handler.HandleAsync(board.Id, status.Id, request, CancellationToken.None);

            status.Name.Should().Be("Ready");
            status.NormalizedName.Should().Be("READY");
            _statusRepository.Verify(x => x.SetOriginalXmin(status, version), Times.Once);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenNameIsMissing(string? name)
        {
            var request = new UpdateStatusRequest(name!, 1);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNameIsTooLong()
        {
            var (_, board, status) = CreateOwnedStatus();
            var request = new UpdateStatusRequest(new string('A', StatusConstants.NameMaxLength + 1), 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            _statusRepository.Setup(x => x.StatusNameExistsAsync(board.Id, request.Name, status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage($"*{StatusConstants.NameMaxLength}*");
            _statusRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Status>(), It.IsAny<uint>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusIsNotOwnedOrMissing()
        {
            var statusId = Guid.NewGuid();
            var request = new UpdateStatusRequest("Ready", 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(statusId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Status?)null);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), statusId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusDoesNotBelongToBoard()
        {
            var (_, board, status) = CreateOwnedStatus();
            var request = new UpdateStatusRequest("Ready", 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), status.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
            _statusRepository.Verify(x => x.StatusNameExistsAsync(board.Id, It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var (project, _, status) = CreateOwnedStatus();
            project.Deactivate();
            var request = new UpdateStatusRequest("Ready", 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(status.BoardId, status.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var (_, board, status) = CreateOwnedStatus();
            board.Deactivate();
            var request = new UpdateStatusRequest("Ready", 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNoChangesDetected()
        {
            var (_, _, status) = CreateOwnedStatus();
            var request = new UpdateStatusRequest("  Open  ", 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);

            var act = async () => await _handler.HandleAsync(status.BoardId, status.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<InvalidInputException>()
                .WithMessage("*No changes*");
            _statusRepository.Verify(x => x.StatusNameExistsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusNameAlreadyExistsOnBoard()
        {
            var (_, board, status) = CreateOwnedStatus();
            var request = new UpdateStatusRequest("done", 1);

            _statusRepository.Setup(x => x.GetOwnedStatusWithBoardAsync(status.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(status);
            _statusRepository.Setup(x => x.StatusNameExistsAsync(board.Id, "done", status.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var act = async () => await _handler.HandleAsync(board.Id, status.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
            _statusRepository.Verify(x => x.SetOriginalXmin(It.IsAny<Status>(), It.IsAny<uint>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        private static (Project Project, Board Board, Status Status) CreateOwnedStatus()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            var status = new Status(board.Id, "Open");

            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            typeof(Status).GetProperty(nameof(Status.Board))!.SetValue(status, board);

            return (project, board, status);
        }
    }
}
