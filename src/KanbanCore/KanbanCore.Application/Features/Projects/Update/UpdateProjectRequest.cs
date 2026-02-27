namespace KanbanCore.Application.Features.Projects.Update
{
    public sealed record UpdateProjectRequest(
        string Name,
        string Description,
        DateTime? StartDate,
        DateTime? EndDate,
        uint Version
    );
}
