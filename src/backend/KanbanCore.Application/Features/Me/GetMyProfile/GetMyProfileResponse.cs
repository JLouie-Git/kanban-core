namespace KanbanCore.Application.Features.Me.GetMyProfile
{
    public sealed record GetMyProfileResponse(
        string? Email, 
        string? UserName,
        string? DisplayName,
        string? PhoneNumber,
        string? ConcurrencyStamp,
        DateTime CreatedAt,
        DateTime UpdatedAt,
        bool EmailConfirmed = false
    );
}
