namespace KanbanCore.Application.Features.Projects.GetDetails
{
    public sealed record GetProjectDetailsResponse(
        string Name, 
        string Description, 
        bool IsActive, 
        DateTime? StartDate, 
        DateTime? EndDate, 
        DateTime CreatedAt, 
        DateTime UpdatedAt,
        DateTime? DeactivatedAt,
        uint Version
        );
}
