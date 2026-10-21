namespace KanbanCore.Application.Features.TaskComments.Update
{
    public sealed record UpdateTaskCommentRequest(string Content, uint Version);
}
