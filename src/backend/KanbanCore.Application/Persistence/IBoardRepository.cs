using KanbanCore.Domain.Entities;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;

namespace KanbanCore.Application.Persistence
{
    public interface IBoardRepository
    {
        Task AddAsync(Board board, CancellationToken ct);
        Task<BoardReadAccessReadModel?> GetBoardReadAccessAsync(Guid boardId, string userId, CancellationToken ct);
        Task<PagedResponse<BoardListItemReadModel>> GetBoardsForUserAsync(
            Guid projectId,
            string userId,
            int page,
            int pageSize,
            CancellationToken ct);

        Task<PagedResponse<ProjectBoardListItemReadModel>> GetProjectBoardListForUserAsync(
            Guid projectId,
            string userId,
            int page,
            int pageSize,
            CancellationToken ct);

        Task<BoardDetailsReadModel?> GetBoardDetailsForUserAsync(
            Guid projectId,
            Guid boardId,
            string userId,
            CancellationToken ct);

        Task<BoardDrawerDetailsReadModel?> GetBoardDrawerDetailsForUserAsync(
            Guid projectId,
            Guid boardId,
            string userId,
            CancellationToken ct);

        Task<BoardWorkspaceSummaryReadModel?> GetBoardWorkspaceSummaryForUserAsync(
            Guid projectId,
            Guid boardId,
            string userId,
            CancellationToken ct);

        Task<Board?> GetByIdForProjectAsync(Guid projectId, Guid boardId, CancellationToken ct);
        Task<Board?> GetOwnedBoardWithColumnsAsync(Guid boardId, string userId, CancellationToken ct);
        Task<Board?> GetOwnedBoardWithStatusesAsync(Guid boardId, string userId, CancellationToken ct);
        Task<bool> BoardNameExistsAsync(Guid projectId, string name, CancellationToken ct);
        Task<bool> BoardNameExistsAsync(Guid projectId, string name, Guid excludedBoardId, CancellationToken ct);
        void SetOriginalXmin(Board board, uint version);
        Task SaveChangesAsync(CancellationToken ct);
    }
}
