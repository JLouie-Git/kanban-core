namespace KanbanCore.Application.Features.Me.Update
{
    public sealed record UpdateMyProfileRequest(
        string Email,
        string UserName,
        string DisplayName,
        string PhoneNumber,
        string ConcurrencyStamp
    );
}
