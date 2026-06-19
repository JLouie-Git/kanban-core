namespace KanbanCore.Application.Features.Boards
{
    public sealed record BoardReadAccessReadModel(
        Guid BoardId,
        Guid ProjectId,
        bool IsProjectActive,
        bool IsProjectOwner,
        bool IsActiveProjectMember);
}
