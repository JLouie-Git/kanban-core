namespace KanbanCore.Application.Features.AdminProjects.GetAll
{
    public sealed record ProjectDetailsDto(
        Guid ProjectId,
        string ProjectName,
        string OwnerId,
        string? OwnerEmail,
        string? OwnerUserName,
        string? OwnerDisplayName,
        bool IsActive
    );
}
