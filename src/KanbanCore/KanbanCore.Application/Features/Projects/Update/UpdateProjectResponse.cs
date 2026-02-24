namespace KanbanCore.Application.Features.Projects.Update
{
    public sealed record UpdateProjectResponse(
        string Name,
        string Description,
        DateTime? StartDate,
        DateTime? EndDate,
        uint Version
    );
}
