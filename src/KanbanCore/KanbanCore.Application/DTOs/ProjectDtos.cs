namespace KanbanCore.Application.DTOs
{
    public sealed record CreateProjectRequest(string Name, string Description);
    public sealed record CreateProjectResponse(Guid Id, string Name, string Description);
    public sealed record OwnProjectSummary(Guid Id, string Name, string Description);
}
