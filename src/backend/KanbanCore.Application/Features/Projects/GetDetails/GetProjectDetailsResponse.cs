namespace KanbanCore.Application.Features.Projects.GetDetails
{
    public sealed record ProjectOwnerResponse(
        string UserId,
        string? DisplayName,
        string? UserName,
        string? Email
    );

    public sealed record GetProjectDetailsResponse(
        string Name,
        string Description,
        bool IsActive,
        bool IsOwner,
        bool IsActiveMember,
        DateTime? StartDate,
        DateTime? EndDate,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        DateTime? DeactivatedAt,
        ProjectOwnerResponse Owner,
        uint Version
    );
}
