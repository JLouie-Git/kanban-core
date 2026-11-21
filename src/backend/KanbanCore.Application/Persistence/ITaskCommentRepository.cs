using KanbanCore.Domain.Entities;
using KanbanCore.Application.Features.TaskComments.Common;
using KanbanCore.Application.Features.TaskComments.GetList;
using KanbanCore.Application.Features.TaskComments.Get;

namespace KanbanCore.Application.Persistence;

public interface ITaskCommentRepository
{
    Task LockWriteContextAsync(Guid projectId, Guid boardId, Guid taskId, string userId, CancellationToken ct);
    Task<bool> RevisionExistsAsync(Guid revisionId, CancellationToken ct);
    Task<IReadOnlyList<TaskCommentRevisionResponse>> GetRevisionsAsync(Guid commentId, CancellationToken ct);
    Task<TaskCommentPageResponse> GetPageAsync(Guid taskId, Guid? parentCommentId, int pageSize, TaskCommentCursor? cursor, CancellationToken ct);
    Task<TaskCommentSnapshotResponse?> GetSnapshotAsync(Guid taskId, Guid commentId, CancellationToken ct);
    Task<TaskComment?> GetAsync(Guid taskId, Guid commentId, CancellationToken ct);
    Task<bool> HasRepliesAsync(Guid taskId, Guid commentId, CancellationToken ct);
    void Add(TaskComment comment);
    void AddRevision(TaskCommentRevision revision);
    void Remove(TaskComment comment);
    void SetOriginalVersion(TaskComment comment, uint version);
    Task SaveChangesAsync(CancellationToken ct);
}
