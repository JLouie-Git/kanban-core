namespace KanbanCore.Application.Features.AdminUsers.GetAll
{
    public sealed record UserDetailsDto(
        string UserId,
        string? Email,
        string? UserName,
        string? DisplayName,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        bool IsActive
    );
}
