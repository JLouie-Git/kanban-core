namespace KanbanCore.Application.Features.Admin.Projects.GetAll
{
    public sealed record ProjectDetailsDto(
        Guid ProjectId,
        string ProjectName,
        string OwnerId,
        string? OwnerEmail,
        string? OwnerUserName,
        string? OwnerDisplayName,
        bool IsActive,
        bool? OwnerIsActive
    );
}
