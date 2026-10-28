using KanbanCore.Tests.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Columns.Create;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class CreateColumnHandlerTests
    {
        private const string OwnerId = "owner-user";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IColumnRepository> _columnRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly CreateColumnHandler _handler;

        public CreateColumnHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _columnRepository = new Mock<IColumnRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(OwnerId);

            _handler = new CreateColumnHandler(
                _boardRepository.Object,
                _columnRepository.Object,
                _currentUser.Object, Mock.Of<IBoardChangeNotifier>(), Mock.Of<IActivityRecorder>(), new TestKanbanUnitOfWork());
        }

        [Fact]
        public async Task HandleAsync_ShouldCreateColumn_WhenRequestIsValid()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            var request = new CreateColumnRequest("  In Progress  ");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _columnRepository.Setup(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            result.BoardId.Should().Be(board.Id);
            result.Name.Should().Be("In Progress");
            result.Order.Should().Be(1);
            result.Version.Should().Be(0);
            board.Columns.Should().ContainSingle(c => c.Name == "In Progress" && c.Order == 1);
            _columnRepository.Verify(x => x.AddAsync(
                It.Is<Column>(c => c.BoardId == board.Id && c.Name == "In Progress" && c.Order == 1),
                It.IsAny<CancellationToken>()), Times.Once);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldAppendColumnAtEnd()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            board.AddColumn("Backlog");
            var request = new CreateColumnRequest("Done");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _columnRepository.Setup(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            result.Order.Should().Be(2);
            board.Columns.OrderBy(c => c.Order).Select(c => c.Name).Should().Equal("Backlog", "Done");
        }

        [Fact]
        public async Task HandleAsync_ShouldAllocateFromMaxExistingOrder_WhenOrdersAreSparse()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            board.Columns.Add(new Column(board.Id, "Backlog", 1));
            board.Columns.Add(new Column(board.Id, "Done", 3));
            var request = new CreateColumnRequest("In Progress");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);
            _columnRepository.Setup(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            result.Order.Should().Be(4);
            _columnRepository.Verify(x => x.AddAsync(
                It.Is<Column>(c => c.BoardId == board.Id && c.Name == "In Progress" && c.Order == 4),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldRetry_WhenColumnOrderAllocationConflicts()
        {
            var firstProject = new Project("Project", "Description", OwnerId);
            var firstBoardSnapshot = new Board(firstProject.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(firstBoardSnapshot, firstProject);

            var secondProject = new Project("Project", "Description", OwnerId);
            var secondBoardSnapshot = new Board(secondProject.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Id))!.SetValue(secondBoardSnapshot, firstBoardSnapshot.Id);
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(secondBoardSnapshot, secondProject);
            secondBoardSnapshot.AddColumn("Backlog");

            var request = new CreateColumnRequest("Done");

            _boardRepository.SetupSequence(x => x.GetOwnedBoardWithColumnsAsync(firstBoardSnapshot.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(firstBoardSnapshot)
                .ReturnsAsync(secondBoardSnapshot);
            _columnRepository.Setup(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _columnRepository.SetupSequence(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ColumnOrderAllocationException())
                .Returns(Task.CompletedTask);

            var result = await _handler.HandleAsync(firstBoardSnapshot.Id, request, CancellationToken.None);

            result.Order.Should().Be(2);
            _boardRepository.Verify(x => x.GetOwnedBoardWithColumnsAsync(firstBoardSnapshot.Id, OwnerId, It.IsAny<CancellationToken>()), Times.Exactly(2));
            _columnRepository.Verify(x => x.AddAsync(
                It.Is<Column>(c => c.BoardId == firstBoardSnapshot.Id && c.Name == "Done" && c.Order == 2),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConcurrencyException_WhenOrderAllocationKeepsConflicting()
        {
            static Board CreateBoardSnapshot(string ownerId)
            {
                var project = new Project("Project", "Description", ownerId);
                var board = new Board(project.Id, "Board");
                typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
                return board;
            }

            var board = CreateBoardSnapshot(OwnerId);
            var request = new CreateColumnRequest("Done");

            _boardRepository.SetupSequence(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board)
                .ReturnsAsync(CreateBoardSnapshot(OwnerId))
                .ReturnsAsync(CreateBoardSnapshot(OwnerId));
            _columnRepository.Setup(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _columnRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ColumnOrderAllocationException());

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should()
                .ThrowAsync<ConcurrencyException>()
                .WithMessage("Column order was modified by another user.");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public async Task HandleAsync_ShouldThrow_WhenNameIsMissing(string? name)
        {
            var request = new CreateColumnRequest(name!);

            var act = async () => await _handler.HandleAsync(Guid.NewGuid(), request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*required*");
            _columnRepository.Verify(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenNameExceedsMaxLength()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            var request = new CreateColumnRequest(new string('A', 26));

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*at most 25*");
            _columnRepository.Verify(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsNotOwnedOrMissing()
        {
            var boardId = Guid.NewGuid();
            var request = new CreateColumnRequest("Backlog");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(boardId, OwnerId, It.IsAny<CancellationToken>()))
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
            var request = new CreateColumnRequest("Backlog");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Project is inactive*");
            _columnRepository.Verify(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsInactive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            board.Deactivate();
            var request = new CreateColumnRequest("Backlog");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*Board is inactive*");
            _columnRepository.Verify(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenColumnNameAlreadyExistsCaseInsensitive()
        {
            var project = new Project("Project", "Description", OwnerId);
            var board = new Board(project.Id, "Board");
            typeof(Board).GetProperty(nameof(Board.Project))!.SetValue(board, project);
            board.AddColumn("Backlog");
            var request = new CreateColumnRequest("  backlog  ");

            _boardRepository.Setup(x => x.GetOwnedBoardWithColumnsAsync(board.Id, OwnerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

            var act = async () => await _handler.HandleAsync(board.Id, request, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("*already exists*");
            _columnRepository.Verify(x => x.AddAsync(It.IsAny<Column>(), It.IsAny<CancellationToken>()), Times.Never);
            _columnRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
