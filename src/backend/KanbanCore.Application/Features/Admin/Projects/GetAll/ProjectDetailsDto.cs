namespace KanbanCore.Application.Features.Admin.Projects.GetAll
{
    public sealed record ProjectDetailsDto(
        Guid ProjectId,
        string ProjectName,
        string Description,
        string OwnerId,
        string? OwnerEmail,
        string? OwnerUserName,
        string? OwnerDisplayName,
        bool IsActive,
        bool? OwnerIsActive,
        DateTime? StartDate,
        DateTime? EndDate,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        DateTime? DeactivatedAt,
        int BoardCount,
        int MemberCount,
        int ActiveMemberCount
    );
}
