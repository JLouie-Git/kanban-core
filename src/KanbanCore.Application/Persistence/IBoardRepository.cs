using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Persistence
{
    public interface IBoardRepository
    {
        Task AddAsync(Board board, CancellationToken ct);
        Task<Board?> GetBoardDetailsForUserAsync(Guid projectId, Guid boardId, string userId, CancellationToken ct);
        Task<bool> BoardNameExistsAsync(Guid projectId, string name, CancellationToken ct);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
