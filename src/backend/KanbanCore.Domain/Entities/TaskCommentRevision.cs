namespace KanbanCore.Domain.Entities;

public class TaskCommentRevision
{
    public Guid Id { get; private set; }
    public Guid CommentId { get; private set; }
    public string Content { get; private set; } = default!;
    public DateTime ReplacedAt { get; private set; }
    public string EditorUserId { get; private set; } = default!;
    public int RevisionNumber { get; private set; }

    private TaskCommentRevision() { }

    public TaskCommentRevision(TaskComment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        Id = Guid.NewGuid();
        CommentId = comment.Id;
        Content = comment.Content;
        // Only the author can edit a comment.
        EditorUserId = comment.AuthorUserId;
        RevisionNumber = checked(comment.RevisionCount + 1);
        ReplacedAt = DateTime.UtcNow;
    }
}
