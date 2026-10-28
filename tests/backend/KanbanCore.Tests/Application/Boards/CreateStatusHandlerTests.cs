using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses.Create;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class CreateStatusHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IStatusRepository> _statusRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly CreateStatusHandler _handler;

        public CreateStatusHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _statusRepository = new Mock<IStatusRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new CreateStatusHandler(
                _boardRepository.Object,
                _statusRepository.Object,
                _currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldCreateStatus_WhenRequestIsValid()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            var request = new CreateStatusRequest("  In Review  ");

            _boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _statusRepository.Setup(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _statusRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            result.BoardId.Should().Be(board.Id);
            result.Name.Should().Be("In Review");
            result.Version.Should().Be(0);
            board.Statuses.Should().ContainSingle(status => status.Name == "In Review");
            _statusRepository.Verify(x => x.AddAsync(
                It.Is<Status>(s => s.BoardId == board.Id && s.Name == "In Review"),
                It.IsAny<CancellationToken>()), Times.Once);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenNameIsMissing(string? name)
        {
            var request = new CreateStatusRequest(name!);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");
            _statusRepository.Verify(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNameExceedsMaxLength()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            var request = new CreateStatusRequest(new string('A', 26));

            _boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*at most 25*");
            _statusRepository.Verify(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsNotOwnedOrMissing()
        {
            var boardId = Guid.NewGuid();
            var request = new CreateStatusRequest("Open");

            _boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(boardId, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Board?)null);

            var act = async () => await _handler.HandleAsync(boardId, request, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenProjectIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            project.Deactivate();
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            var request = new CreateStatusRequest("Open");

            _boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _statusRepository.Verify(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            board.Deactivate();
            var request = new CreateStatusRequest("Open");

            _boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _statusRepository.Verify(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenStatusNameAlreadyExistsCaseInsensitive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            board.AddStatus("Open");
            var request = new CreateStatusRequest("  open  ");

            _boardRepository.Setup(x => x.GetOwnedBoardWithStatusesAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
            _statusRepository.Verify(x => x.AddAsync(It.IsAny<Status>(), It.IsAny<CancellationToken>()), Times.Never);
            _statusRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
