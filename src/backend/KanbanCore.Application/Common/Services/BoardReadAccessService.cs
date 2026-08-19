using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Common.Services
{
    internal sealed class BoardReadAccessService : IBoardReadAccessService
    {
        private readonly IBoardRepository _boardRepository;

        public BoardReadAccessService(IBoardRepository boardRepository)
        {
            _boardRepository = boardRepository;
        }

        public async Task EnsureCanReadBoardAsync(
            Guid boardId,
            string requestorUserId,
            string notFoundMessage,
            CancellationToken ct)
        {
            var access = await _boardRepository.GetBoardReadAccessAsync(boardId, requestorUserId, ct);
            if (access is null || (!access.IsProjectOwner && !access.IsActiveProjectMember))
                throw new NotFoundException(notFoundMessage);

            if (!access.IsProjectActive && !access.IsProjectOwner)
                throw new ConflictException("Project is inactive.");
        }
    }
}
