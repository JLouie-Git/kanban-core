namespace KanbanCore.Application.Features.Projects.GetMine
{
    public sealed record GetMyProjectResponse(Guid Id, string Name, string Description, bool IsActive);
}
