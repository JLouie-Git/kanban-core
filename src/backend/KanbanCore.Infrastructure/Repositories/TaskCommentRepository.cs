using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.GetList;
using KanbanCore.Application.Features.TaskComments.Get;
using KanbanCore.Domain.Entities;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Infrastructure.Repositories;

public sealed class TaskCommentRepository : ITaskCommentRepository
{
    private readonly KanbanDbContext _db;
    private readonly AppDbContext _identity;

    public TaskCommentRepository(KanbanDbContext db, AppDbContext identity)
    {
        _db = db;
        _identity = identity;
    }

    public async Task LockWriteContextAsync(Guid projectId, Guid boardId, Guid taskId, string userId, CancellationToken ct)
    {
        if (_db.UnitOfWorkTransaction is null ||
            !ReferenceEquals(_db.Database.CurrentTransaction, _db.UnitOfWorkTransaction))
            throw new InvalidOperationException("Comment write locks require a transaction owned by the Kanban unit of work.");

        // Hold access and activation state through commit. Lock parents before children,
        // including the board before the task to match task finished-state writes.
        // Serializable isolation rejects rows changed since the access checks read them.
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Projects\" WHERE \"Id\" = {projectId} FOR SHARE", ct);
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"ProjectMembers\" WHERE \"ProjectId\" = {projectId} AND \"UserId\" = {userId} FOR SHARE", ct);
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Boards\" WHERE \"Id\" = {boardId} AND \"ProjectId\" = {projectId} FOR SHARE", ct);
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Tasks\" WHERE \"Id\" = {taskId} AND \"BoardId\" = {boardId} FOR SHARE", ct);
    }

    public Task<bool> RevisionExistsAsync(Guid revisionId, CancellationToken ct)
        => _db.TaskCommentRevisions.AsNoTracking().AnyAsync(revision => revision.Id == revisionId, ct);

    public async Task<IReadOnlyList<TaskCommentRevisionResponse>> GetRevisionsAsync(Guid commentId, CancellationToken ct)
    {
        var revisions = await _db.TaskCommentRevisions.AsNoTracking()
            .Where(r => r.CommentId == commentId)
            .OrderBy(r => r.RevisionNumber)
            .Select(r => new TaskCommentRevisionResponse(
                r.Id, r.CommentId, r.Content, r.EditorUserId, r.RevisionNumber, r.ReplacedAt, null, null))
            .ToListAsync(ct);

        var editorIds = revisions.Select(r => r.EditorUserId).Distinct().ToArray();
        if (editorIds.Length == 0) 
            return revisions;

        var editors = await _identity.Users.AsNoTracking()
            .Where(u => editorIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.UserName })
            .ToDictionaryAsync(u => u.Id, ct);

        return revisions.Select(revision => {
            editors.TryGetValue(revision.EditorUserId, out var editor);
            return revision with { EditorDisplayName = editor?.DisplayName, EditorUserName = editor?.UserName };
        }).ToList();
    }

    public async Task<TaskCommentPageResponse> GetPageAsync(
        Guid taskId, Guid? parentCommentId, int pageSize, TaskCommentCursor? cursor, CancellationToken ct)
    {
        var query = _db.TaskComments.AsNoTracking()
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
                _db.TaskComments.Count(r => r.TaskId == taskId && r.ParentCommentId == c.Id),
                c.UpdatedAt > c.CreatedAt,
                null,
                null
            )).Take(pageSize + 1).ToListAsync(ct);

        string? nextCursor = null;
        if (items.Count > pageSize) {
            items.RemoveAt(pageSize);
            var last = items[^1];
            nextCursor = new TaskCommentCursor(taskId, parentCommentId, last.CreatedAt, last.Id).Encode();
        }

        var authorIds = items.Select(c => c.AuthorUserId).Distinct().ToArray();
        if (authorIds.Length > 0) {
            var authors = await _identity.Users.AsNoTracking()
                .Where(u => authorIds.Contains(u.Id))
                .Select(u => new { u.Id, u.DisplayName, u.UserName })
                .ToDictionaryAsync(u => u.Id, ct);

            items = items.Select(comment => {
                authors.TryGetValue(comment.AuthorUserId, out var author);
                return comment with { AuthorDisplayName = author?.DisplayName, AuthorUserName = author?.UserName };
            }).ToList();
        }

        return new TaskCommentPageResponse(items, nextCursor);
    }

    public Task<TaskCommentSnapshotResponse?> GetSnapshotAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => _db.TaskComments.AsNoTracking()
            .Where(comment => comment.TaskId == taskId && comment.Id == commentId)
            .Select(comment => new TaskCommentSnapshotResponse(
                comment.Id,
                comment.Content,
                comment.Version,
                comment.UpdatedAt,
                comment.UpdatedAt > comment.CreatedAt,
                _db.TaskComments.Count(reply => reply.TaskId == taskId && reply.ParentCommentId == comment.Id)))
            .SingleOrDefaultAsync(ct);

    public Task<TaskComment?> GetAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => _db.TaskComments.SingleOrDefaultAsync(c => c.TaskId == taskId && c.Id == commentId, ct);

    public Task<bool> HasRepliesAsync(Guid taskId, Guid commentId, CancellationToken ct)
        => _db.TaskComments.AnyAsync(c => c.TaskId == taskId && c.ParentCommentId == commentId, ct);

    public void Add(TaskComment comment) 
        => _db.TaskComments.Add(comment);

    public void AddRevision(TaskCommentRevision revision) 
        => _db.TaskCommentRevisions.Add(revision);

    public void Remove(TaskComment comment) 
        => _db.TaskComments.Remove(comment);

    public void SetOriginalVersion(TaskComment comment, uint version)
        => _db.Entry(comment).Property(c => c.Version).OriginalValue = version;

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try {
            await _db.SaveChangesAsync(ct);
        } catch (DbUpdateConcurrencyException ex) {
            var comment = (TaskComment)ex.Entries.Single().Entity;
            throw await GetConcurrencyExceptionAsync(comment.Id, ct);
        } catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_TaskCommentRevisions_CommentId_RevisionNumber" }) {
            // Concurrent edits may insert the same revision number before updating the comment.
            var comment = _db.ChangeTracker.Entries<TaskComment>()
                .Single(e => e.State == EntityState.Modified).Entity;

            throw await GetConcurrencyExceptionAsync(comment.Id, ct);
        } catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }) {
            var modifiedComment = _db.ChangeTracker.Entries<TaskComment>()
                .SingleOrDefault(e => e.State == EntityState.Modified);

            if (modifiedComment is not null) {
                var commentExists = await _db.TaskComments.AsNoTracking()
                    .AnyAsync(c => c.Id == modifiedComment.Entity.Id, ct);

                if (!commentExists)
                    throw new NotFoundException("Comment was deleted or does not exist.");
            }

            // The task or parent may be deleted, or a reply added, after validation.
            throw new ConflictException("Comment relationships changed. Refresh and try again.");
        }
    }

    private async Task<Exception> GetConcurrencyExceptionAsync(Guid commentId, CancellationToken ct)
    {
        var commentExists = await _db.TaskComments.AsNoTracking()
            .AnyAsync(c => c.Id == commentId, ct);

        if (!commentExists)
            return new NotFoundException("Comment was deleted or does not exist.");

        return new ConcurrencyException("Comment was modified by another session. Reload before trying again.");
    }
}
