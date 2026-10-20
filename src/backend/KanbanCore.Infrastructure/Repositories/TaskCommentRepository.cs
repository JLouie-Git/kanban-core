using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class TaskCommentRepository(KanbanDbContext db) : ITaskCommentRepository
{
    public async Task<IReadOnlyList<TaskComment>> GetListAsync(Guid taskId, CancellationToken ct)
        => await db.TaskComments.AsNoTracking().Where(c => c.TaskId == taskId)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(ct);

    public Task<TaskComment?> GetAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => db.TaskComments.SingleOrDefaultAsync(c => c.TaskId == taskId && c.Id == commentId, ct);

    public Task<bool> HasRepliesAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => db.TaskComments.AnyAsync(c => c.TaskId == taskId && c.ParentCommentId == commentId, ct);

    public void Add(TaskComment comment) => db.TaskComments.Add(comment);
    public void Remove(TaskComment comment) => db.TaskComments.Remove(comment);
    public void SetOriginalVersion(TaskComment comment, uint version)
        => db.Entry(comment).Property(c => c.Version).OriginalValue = version;

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try {
            await db.SaveChangesAsync(ct);
        } catch (DbUpdateConcurrencyException) {
            throw new ConcurrencyException("Comment was modified or deleted by another request. Refresh and try again.");
        } catch (DbUpdateException ex) 
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }) {
            // The task or parent may be deleted, or a reply added, after validation.
            throw new ConflictException("Comment relationships changed. Refresh and try again.");
        }
    }
}
