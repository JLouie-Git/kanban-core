using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Pagination;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Boards.GetDetails;
using KanbanCore.Application.Features.Boards.GetDrawerDetails;
using KanbanCore.Application.Features.Boards.GetList;
using KanbanCore.Application.Features.Boards.GetProjectList;
using KanbanCore.Application.Features.Boards.GetWorkspaceSummary;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Services;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories
{
    public sealed class BoardRepository : IBoardRepository
    {
        private readonly KanbanDbContext _kanbanDbContext;

        public BoardRepository(KanbanDbContext kanbanDbContext)
        {
            _kanbanDbContext = kanbanDbContext;
        }

        public Task AddAsync(Board board, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            // Track only the board: a retry can retain navigation objects from a rolled-back attempt.
            _kanbanDbContext.Entry(board).State = EntityState.Added;
            return Task.CompletedTask;
        }

        public async Task<BoardReadAccessReadModel?> GetBoardReadAccessAsync(
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b => b.Id == boardId)
                .Select(b => new BoardReadAccessReadModel(
                    b.Id,
                    b.ProjectId,
                    b.Project.IsActive,
                    b.Project.OwnerUserId == userId,
                    b.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<PagedResponse<BoardListItemReadModel>> GetBoardsForUserAsync(
            Guid projectId,
            string userId,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b =>
                    b.ProjectId == projectId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)));

            var totalCount = await baseQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await baseQuery
                .OrderByDescending(b => b.IsActive)
                .ThenBy(b => b.StartDate.HasValue ? 0 : 1)
                .ThenBy(b => b.StartDate)
                .ThenByDescending(b => b.UpdatedAt)
                .ThenBy(b => b.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(b => new BoardListItemReadModel(
                    b.Id,
                    b.Name,
                    b.StartDate,
                    b.EndDate,
                    b.IsActive,
                    b.TaskItems.Count,
                    b.TaskItems.Any(task => task.IsActive) &&
                        b.TaskItems
                            .Where(task => task.IsActive)
                            .All(task => StatusOutcomeRules.TerminalOutcomes.Contains(task.Status.Outcome)),
                    b.FinishedAt))
                .ToListAsync(ct);

            return new PagedResponse<BoardListItemReadModel>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages);
        }

        public async Task<PagedResponse<ProjectBoardListItemReadModel>> GetProjectBoardListForUserAsync(
            Guid projectId,
            string userId,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            var baseQuery = _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b =>
                    b.ProjectId == projectId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)));

            var totalCount = await baseQuery.CountAsync(ct);
            var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

            var items = await baseQuery
                .OrderByDescending(b => b.IsActive)
                .ThenBy(b => b.StartDate.HasValue ? 0 : 1)
                .ThenBy(b => b.StartDate)
                .ThenByDescending(b => b.UpdatedAt)
                .ThenBy(b => b.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(b => new ProjectBoardListItemReadModel(
                    b.Id,
                    b.Name,
                    b.StartDate,
                    b.EndDate,
                    b.IsActive,
                    b.TaskItems.Count,
                    b.TaskItems.Any(task => task.IsActive) &&
                        b.TaskItems
                            .Where(task => task.IsActive)
                            .All(task => StatusOutcomeRules.TerminalOutcomes.Contains(task.Status.Outcome)),
                    b.FinishedAt))
                .ToListAsync(ct);

            return new PagedResponse<ProjectBoardListItemReadModel>(
                items,
                page,
                pageSize,
                totalCount,
                totalPages);
        }

        public async Task<BoardDetailsReadModel?> GetBoardDetailsForUserAsync(
            Guid projectId,
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b =>
                    b.Id == boardId &&
                    b.ProjectId == projectId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .Select(b => new BoardDetailsReadModel(
                    b.Id,
                    b.ProjectId,
                    b.Name,
                    b.Description,
                    b.StartDate,
                    b.EndDate,
                    b.IsActive,
                    b.CreatedAt,
                    b.UpdatedAt,
                    b.DeactivatedAt,
                    b.Version,
                    b.TaskItems.Any(task => task.IsActive) &&
                        b.TaskItems
                            .Where(task => task.IsActive)
                            .All(task => StatusOutcomeRules.TerminalOutcomes.Contains(task.Status.Outcome)),
                    b.FinishedAt))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<BoardDrawerDetailsReadModel?> GetBoardDrawerDetailsForUserAsync(
            Guid projectId,
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b =>
                    b.Id == boardId &&
                    b.ProjectId == projectId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .Select(b => new BoardDrawerDetailsReadModel(
                    b.Id,
                    b.Name,
                    b.Description,
                    b.StartDate,
                    b.EndDate,
                    b.IsActive,
                    b.CreatedAt,
                    b.UpdatedAt,
                    b.Version,
                    b.TaskItems.Any(task => task.IsActive) &&
                        b.TaskItems
                            .Where(task => task.IsActive)
                            .All(task => StatusOutcomeRules.TerminalOutcomes.Contains(task.Status.Outcome)),
                    b.FinishedAt))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<BoardWorkspaceSummaryReadModel?> GetBoardWorkspaceSummaryForUserAsync(
            Guid projectId,
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Where(b =>
                    b.Id == boardId &&
                    b.ProjectId == projectId &&
                    (b.Project.OwnerUserId == userId ||
                        b.Project.Members.Any(m => m.UserId == userId && m.IsActive)))
                .Select(b => new BoardWorkspaceSummaryReadModel(
                    b.Id,
                    b.ProjectId,
                    b.Name,
                    b.StartDate,
                    b.EndDate,
                    b.Project.Members.Any(m => m.UserId == userId && m.IsActive),
                    b.IsActive,
                    b.TaskItems.Any(task => task.IsActive) &&
                        b.TaskItems
                            .Where(task => task.IsActive)
                            .All(task => StatusOutcomeRules.TerminalOutcomes.Contains(task.Status.Outcome)),
                    b.FinishedAt))
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Board?> GetByIdForProjectAsync(
            Guid projectId,
            Guid boardId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .Where(b => b.Id == boardId && b.ProjectId == projectId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Board?> GetOwnedBoardWithColumnsAsync(
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Include(b => b.Project)
                .Include(b => b.Columns)
                .Where(b => b.Id == boardId && b.Project.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public async Task<Board?> GetOwnedBoardWithStatusesAsync(
            Guid boardId,
            string userId,
            CancellationToken ct)
        {
            return await _kanbanDbContext.Boards
                .AsNoTracking()
                .Include(b => b.Project)
                .Include(b => b.Statuses)
                .Where(b => b.Id == boardId && b.Project.OwnerUserId == userId)
                .FirstOrDefaultAsync(ct);
        }

        public Task<bool> BoardNameExistsAsync(Guid projectId, string name, CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);

            return _kanbanDbContext.Boards
                .AsNoTracking()
                .AnyAsync(b => b.ProjectId == projectId && b.NormalizedName == normalizedName, ct);
        }

        public Task<bool> BoardNameExistsAsync(
            Guid projectId,
            string name,
            Guid excludedBoardId,
            CancellationToken ct)
        {
            var normalizedName = NameNormalizer.Normalize(name);

            return _kanbanDbContext.Boards
                .AsNoTracking()
                .AnyAsync(
                    b => b.ProjectId == projectId &&
                        b.Id != excludedBoardId &&
                        b.NormalizedName == normalizedName,
                    ct);
        }

        public void SetOriginalXmin(Board board, uint version)
        {
            _kanbanDbContext.Entry(board)
                .Property(b => b.Version)
                .OriginalValue = version;
        }

        public async Task SaveChangesAsync(CancellationToken ct)
        {
            try {
                await _kanbanDbContext.SaveChangesAsync(ct);
            } catch (DbUpdateConcurrencyException) {
                throw new ConcurrencyException("Board was modified by another user.");
            } catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException pgEx &&
                    pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                var message = pgEx.ConstraintName switch {
                    "IX_Boards_ProjectId_NormalizedName" => "Board name already exists.",
                    "IX_Boards_ProjectId_Name_CI" => "Board name already exists.",
                    "IX_Columns_BoardId_NormalizedName" => "Column name already exists.",
                    _ => "A duplicate record already exists."
                };

                throw new ConflictException(message);
            }
        }
    }
}
