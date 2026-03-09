namespace KanbanCore.Application.Features.Me.GetMyProfile
{
    public sealed record GetMyProfileResponse(
        string Id, 
        string? Email, 
        string? UserName,
        string? DisplayName,
        string? PhoneNumber,
        string? ConcurrencyStamp,
        bool IsActive,
        DateTime CreatedAt,
        DateTime UpdatedAt
    );
}
