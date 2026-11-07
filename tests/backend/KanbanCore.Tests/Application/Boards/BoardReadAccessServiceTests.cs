using KanbanCore.Application.Features.Boards.Common;
using FluentAssertions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Persistence;
using Moq;

namespace KanbanCore.Tests.Application.Boards
{
    public class BoardReadAccessServiceTests
    {
        private const string UserId = "user-123";
        private readonly Mock<IBoardRepository> _boardRepository;
        private readonly BoardReadAccessService _service;

        public BoardReadAccessServiceTests()
        {
            _boardRepository = new Mock<IBoardRepository>();
            _service = new BoardReadAccessService(_boardRepository.Object);
        }

        [Fact]
        public async Task EnsureCanReadBoardAsync_ShouldAllowActiveMemberOnActiveProject()
        {
            var boardId = Guid.NewGuid();

            _boardRepository.Setup(x => x.GetBoardReadAccessAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardReadAccessReadModel(
                    boardId,
                    Guid.NewGuid(),
                    true,
                    false,
                    true));

            var act = async () => await _service.EnsureCanReadBoardAsync(boardId, UserId, "Board not found.", CancellationToken.None);

            await act.Should().NotThrowAsync();
        }

        [Fact]
        public async Task EnsureCanReadBoardAsync_ShouldAllowOwnerOnInactiveProject()
        {
            var boardId = Guid.NewGuid();

            _boardRepository.Setup(x => x.GetBoardReadAccessAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardReadAccessReadModel(
                    boardId,
                    Guid.NewGuid(),
                    false,
                    true,
                    false));

            var act = async () => await _service.EnsureCanReadBoardAsync(boardId, UserId, "Board not found.", CancellationToken.None);

            await act.Should().NotThrowAsync();
        }

        [Fact]
        public async Task EnsureCanReadBoardAsync_ShouldThrowConflictForActiveMemberOnInactiveProject()
        {
            var boardId = Guid.NewGuid();

            _boardRepository.Setup(x => x.GetBoardReadAccessAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new BoardReadAccessReadModel(
                    boardId,
                    Guid.NewGuid(),
                    false,
                    false,
                    true));

            var act = async () => await _service.EnsureCanReadBoardAsync(boardId, UserId, "Board not found.", CancellationToken.None);

            await act.Should().ThrowAsync<ConflictException>()
                .WithMessage("Project is inactive.");
        }

        [Fact]
        public async Task EnsureCanReadBoardAsync_ShouldThrowNotFoundWhenBoardIsMissingOrInaccessible()
        {
            var boardId = Guid.NewGuid();

            _boardRepository.Setup(x => x.GetBoardReadAccessAsync(boardId, UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((BoardReadAccessReadModel?)null);

            var act = async () => await _service.EnsureCanReadBoardAsync(boardId, UserId, "Board not found.", CancellationToken.None);

            await act.Should().ThrowAsync<NotFoundException>()
                .WithMessage("Board not found.");
        }
    }
}
