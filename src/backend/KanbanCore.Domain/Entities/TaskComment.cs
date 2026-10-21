using KanbanCore.Domain.Common;
using KanbanCore.Domain.Constants;

namespace KanbanCore.Domain.Entities;

public class TaskComment
{
    public Guid Id { get; private set; }
    public Guid TaskId { get; private set; }
    public Guid? ParentCommentId { get; private set; }
    public string AuthorUserId { get; private set; } = default!;
    public string Content { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public uint Version { get; private set; }
    public int RevisionCount { get; private set; }

    private TaskComment() { }

    public TaskComment(Guid taskId, string authorUserId, string content, TaskComment? parent = null)
    {
        DomainGuard.AgainstEmptyGuid(taskId, nameof(taskId), "Task ID is required.");
        DomainGuard.AgainstNullOrWhiteSpace(authorUserId, nameof(authorUserId), "Author is required.");

        if (authorUserId.Length > TaskCommentConstants.AuthorUserIdMaxLength)
            throw new ArgumentException("Author ID is too long.", nameof(authorUserId));

        if (parent is not null && parent.TaskId != taskId)
            throw new ArgumentException("Parent comment must belong to the same task.", nameof(parent));

        Id = Guid.NewGuid();
        TaskId = taskId;
        AuthorUserId = authorUserId;
        ParentCommentId = parent?.ParentCommentId ?? parent?.Id;
        Content = NormalizeContent(content);
        CreatedAt = UpdatedAt = DateTime.UtcNow;
    }

    public void UpdateContent(string content)
    {
        Content = NormalizeContent(content);
        RevisionCount++;
        UpdatedAt = DateTime.UtcNow;
    }

    private static string NormalizeContent(string content)
    {
        DomainGuard.AgainstNullOrWhiteSpace(content, nameof(content), "Comment content is required.");
        var normalized = content.Trim();

        if (normalized.Length > TaskCommentConstants.ContentMaxLength)
            throw new ArgumentException($"Comment content must be at most {TaskCommentConstants.ContentMaxLength} characters.", nameof(content));

        return normalized;
    }
}
