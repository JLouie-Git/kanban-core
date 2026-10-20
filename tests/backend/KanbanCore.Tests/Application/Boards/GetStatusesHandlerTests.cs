using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Statuses.GetList;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class GetStatusesHandlerTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardReadAccessService> _boardReadAccessService;
        private readonly Mock<IStatusRepository> _statusRepository;
        private readonly Mock<ICurrentUser> _currentUser;
        private readonly GetStatusesHandler _handler;

        public GetStatusesHandlerTests()
        {
            _boardReadAccessService = new Mock<IBoardReadAccessService>();
            _statusRepository = new Mock<IStatusRepository>();
            _currentUser = new Mock<ICurrentUser>();

            _currentUser.Setup(x => x.UserId).Returns(UserId);
            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    It.IsAny<Guid>(),
                    UserId,
                    "Board not found.",
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            _handler = new GetStatusesHandler(
                _boardReadAccessService.Object,
                _statusRepository.Object,
                _currentUser.Object);
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnStatusesInRepositoryOrder()
        {
            var boardId = Guid.NewGuid();
            var firstStatusId = Guid.NewGuid();
            var secondStatusId = Guid.NewGuid();

            _statusRepository.Setup(x => x.GetStatusesForBoardForUserAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<StatusListItemReadModel>
                {
                    new(firstStatusId, boardId, "Blocked", 11, true, StatusOutcome.None, 2),
                    new(secondStatusId, boardId, "Open", 12, true, StatusOutcome.Completed, 5)
                });

            var result = await _handler.HandleAsync(boardId, CancellationToken.None);

            result.Should().Equal(
                new GetStatusListItemResponse(firstStatusId, boardId, "Blocked", 11, true, StatusOutcome.None, 2),
                new GetStatusListItemResponse(secondStatusId, boardId, "Open", 12, true, StatusOutcome.Completed, 5));
        }

        [Fact]
        public async Task HandleAsync_ShouldReturnEmptyList_WhenBoardHasNoStatuses()
        {
            var boardId = Guid.NewGuid();

            _statusRepository.Setup(x => x.GetStatusesForBoardForUserAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<StatusListItemReadModel>());

            var result = await _handler.HandleAsync(boardId, CancellationToken.None);

            result.Should().BeEmpty();
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowNotFound_WhenBoardIsMissingOrNotAccessible()
        {
            var boardId = Guid.NewGuid();

            _statusRepository.Setup(x => x.GetStatusesForBoardForUserAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<StatusListItemReadModel>?)null);

            var act = async () => await _handler.HandleAsync(boardId, CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Board not found.");
        }

        [Fact]
        public async Task HandleAsync_ShouldThrowConflict_WhenProjectIsInactive()
        {
            var boardId = Guid.NewGuid();

            _boardReadAccessService.Setup(x => x.EnsureCanReadBoardAsync(
                    boardId,
                    UserId,
                    "Board not found.",
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ConflictException("Project is inactive."));

            var act = async () => await _handler.HandleAsync(boardId, CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");

            _statusRepository.Verify(x => x.GetStatusesForBoardForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task HandleAsync_ShouldThrow_WhenBoardIdIsEmpty()
        {
            var act = async () => await _handler.HandleAsync(Guid.Empty, CancellationToken.None);

            await act.Should().ThrowAsync<ArgumentException>()
                .WithMessage("*Board ID is required*");

            _statusRepository.Verify(x => x.GetStatusesForBoardForUserAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
