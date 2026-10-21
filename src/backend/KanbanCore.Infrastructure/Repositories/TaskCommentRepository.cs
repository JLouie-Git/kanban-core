using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.GetList;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class TaskCommentRepository(KanbanDbContext db) : ITaskCommentRepository
{
    public async Task<IReadOnlyList<TaskCommentRevisionResponse>> GetRevisionsAsync(Guid commentId, CancellationToken ct)
        => await db.TaskCommentRevisions.AsNoTracking()
            .Where(r => r.CommentId == commentId)
            .OrderBy(r => r.RevisionNumber)
            .Select(r => new TaskCommentRevisionResponse(
                r.Id, r.CommentId, r.Content, r.EditorUserId, r.RevisionNumber, r.ReplacedAt))
            .ToListAsync(ct);

    public async Task<TaskCommentPageResponse> GetPageAsync(
        Guid taskId, Guid? parentCommentId, int pageSize, TaskCommentCursor? cursor, CancellationToken ct)
    {
        var query = db.TaskComments.AsNoTracking()
            .Where(c => c.TaskId == taskId && c.ParentCommentId == parentCommentId);

        if (cursor is not null)
            query = query.Where(
                    c => c.CreatedAt > cursor.CreatedAt ||
                    (c.CreatedAt == cursor.CreatedAt && c.Id.CompareTo(cursor.Id) > 0)
                );

        var items = await query.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new TaskCommentResponse(
                c.Id,
                c.TaskId,
                c.ParentCommentId,
                c.AuthorUserId,
                c.Content,
                c.CreatedAt,
                c.UpdatedAt,
                c.Version,
                db.TaskComments.Count(r => r.TaskId == taskId && r.ParentCommentId == c.Id),
                c.UpdatedAt > c.CreatedAt
            )).Take(pageSize + 1).ToListAsync(ct);

        string? nextCursor = null;
        if (items.Count > pageSize) {
            items.RemoveAt(pageSize);
            var last = items[^1];
            nextCursor = new TaskCommentCursor(taskId, parentCommentId, last.CreatedAt, last.Id).Encode();
        }

        return new TaskCommentPageResponse(items, nextCursor);
    }

    public Task<TaskComment?> GetAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => db.TaskComments.SingleOrDefaultAsync(c => c.TaskId == taskId && c.Id == commentId, ct);

    public Task<bool> HasRepliesAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => db.TaskComments.AnyAsync(c => c.TaskId == taskId && c.ParentCommentId == commentId, ct);

    public void Add(TaskComment comment) 
        => db.TaskComments.Add(comment);

    public void AddRevision(TaskCommentRevision revision) 
        => db.TaskCommentRevisions.Add(revision);

    public void Remove(TaskComment comment) 
        => db.TaskComments.Remove(comment);

    public void SetOriginalVersion(TaskComment comment, uint version)
        => db.Entry(comment).Property(c => c.Version).OriginalValue = version;

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try {
            await db.SaveChangesAsync(ct);
        } catch (DbUpdateConcurrencyException) {
            throw new ConcurrencyException("Comment was modified or deleted by another request. Refresh and try again.");
        } catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_TaskCommentRevisions_CommentId_RevisionNumber" }) {
            // Concurrent edits may insert the same revision number before updating the comment.
            throw new ConcurrencyException("Comment was modified or deleted by another request. Refresh and try again.");
        } catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }) {
            // The task or parent may be deleted, or a reply added, after validation.
            throw new ConflictException("Comment relationships changed. Refresh and try again.");
        }
    }
}
