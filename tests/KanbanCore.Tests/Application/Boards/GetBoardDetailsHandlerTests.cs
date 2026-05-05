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
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetBoardDetailsHandler _handler;

        public GetBoardDetailsHandlerTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);

            _handler = new GetBoardDetailsHandler(_boardRepository.Object, _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnFullBoardDetails()
        {
            var projectId = Guid.NewGuid();
            var startDate = DateTime.UtcNow.Date.AddDays(-1);
            var endDate = DateTime.UtcNow.Date.AddDays(1);
            var board = new Board(projectId, "Sprint Board", "Delivery work", startDate, endDate);
            board.Deactivate();

            _boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(projectId, board.Id, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(board);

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

            _boardRepository.Setup(x => x.GetBoardDetailsForUserAsync(projectId, boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Board?)null);

            var act = async () => await _handler.HandleAsync(projectId, boardId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("*not found*");
        }
    }
}
