using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class GetBoardDetailsHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly Mock<IProjectRepository> _projectRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetBoardDetailsHandler _handler;

        public GetBoardDetailsHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _projectRepository = new Mock<IProjectRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);

            _handler = new GetBoardDetailsHandler(
                _boardRepository.Object,
                _projectRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnFullBoardDetails()
        {
            var projectId = Guid.NewGuid();
            var startDate = DateTime.UtcNow.Date.AddDays(-1);
            var endDate = DateTime.UtcNow.Date.AddDays(1);
            var board = new Board(projectId, "Sprint Board", "Delivery work", startDate, endDate);
            board.Deactivate();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(projectId, board.Id, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardDetailsReadModel(
                    board.Id, board.ProjectId, board.Name, board.Description, board.StartDate, board.EndDate,
                    board.IsActive, board.CreatedAt, board.UpdatedAt, board.DeactivatedAt, board.Version));

            var result = await _handler.HandleAsync(projectId, board.Id, CancellationToken.None);

            result.Should().BeEquivalentTo(new GetBoardDetailsResponse(
                board.Id,
                board.ProjectId,
                board.Name,
                board.Description,
                board.StartDate,
                board.EndDate,
                board.IsActive,
                BoardStatus.Ongoing,
                board.CreatedAt,
                board.UpdatedAt,
                board.DeactivatedAt,
                board.Version));
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIsNotFoundOrNotAccessible()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, true));
            _boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(projectId, boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((BoardDetailsReadModel?)null);

            var act = async () => await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnDetails_WhenProjectIsInactiveAndRequestorIsOwner()
        {
            var projectId = Guid.NewGuid();
            var board = new Board(projectId, "Sprint Board", "Delivery work", null, null);

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(projectId, board.Id, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardDetailsReadModel(
                    board.Id, board.ProjectId, board.Name, board.Description, board.StartDate, board.EndDate,
                    board.IsActive, board.CreatedAt, board.UpdatedAt, board.DeactivatedAt, board.Version));

            var result = await _handler.HandleAsync(projectId, board.Id, CancellationToken.None);

            result.Id.Should().Be(board.Id);
            _boardRepository.Verify(x => x.GetBoardDetailsForUserAsync(projectId, board.Id, UserId, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactiveAndRequestorIsNotOwner()
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();

            _projectRepository.Setup(x => x.CanAccessProjectAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            _projectRepository.Setup(x => x.GetProjectStatusAsync(projectId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((true, false));
            _projectRepository.Setup(x => x.IsProjectOwnerAsync(projectId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            var act = async () => await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _boardRepository.Verify(x => x.GetBoardDetailsForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
