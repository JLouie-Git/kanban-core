namespace KanbanCore.Application.Features.Projects.Create
{
    public sealed record CreateProjectRequest(
        string Name,
        string Description,
        DateTime? StartDate = null,
        DateTime? EndDate = null);
}
