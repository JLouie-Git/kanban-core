using KanbanCore.Domain.Entities;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards.GetList;

namespace KanbanCore.Application.Persistence
{
    public interface IBoardRepository
    {
        Task AddAsync(Board board, CancellationToken ct);
        Task<PagedResponse<BoardListItemReadModel>> GetBoardsForUserAsync(Guid projectId, string userId, int page, int pageSize, CancellationToken ct);
        Task<Board?> GetBoardDetailsForUserAsync(Guid projectId, Guid boardId, string userId, CancellationToken ct);
        Task<bool> BoardNameExistsAsync(Guid projectId, string name, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
