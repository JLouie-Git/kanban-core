namespace KanbanCore.Domain.Entities;

public class TaskCommentRevision
{
    public Guid Id { get; private set; }
    public Guid CommentId { get; private set; }
    public string Content { get; private set; } = default!;
    public DateTime ReplacedAt { get; private set; }

    private TaskCommentRevision() { }

    public TaskCommentRevision(TaskComment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        Id = Guid.NewGuid();
        CommentId = comment.Id;
        Content = comment.Content;
        ReplacedAt = DateTime.UtcNow;
    }
}
