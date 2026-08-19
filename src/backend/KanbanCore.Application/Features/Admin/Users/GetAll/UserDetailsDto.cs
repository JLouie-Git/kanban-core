namespace KanbanCore.Application.Features.Admin.Users.GetAll
{
    public sealed record UserDetailsDto(
        string UserId,
        string? Email,
        string? UserName,
        string? DisplayName,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        DateTime? DeactivatedAt,
        bool IsActive,
        int OwnedProjectCount = 0,
        int ActiveOwnedProjectCount = 0,
        int InactiveOwnedProjectCount = 0,
        int ActiveMembershipCount = 0,
        int InactiveMembershipCount = 0,
        int DeactivatedProjectsCount = 0
    );
}
