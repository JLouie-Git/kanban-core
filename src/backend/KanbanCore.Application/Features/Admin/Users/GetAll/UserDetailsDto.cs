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
        bool IsActive
    );
}
