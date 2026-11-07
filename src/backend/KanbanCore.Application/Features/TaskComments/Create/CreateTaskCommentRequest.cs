namespace KanbanCore.Application.Features.TaskComments.Create
{
    public sealed record CreateTaskCommentRequest(string Content, Guid? ParentCommentId = null);
}
