namespace KanbanCore.Application.Features.Me.Update
{
    [System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
    public sealed record UpdateMyProfileRequest(
        string UserName,
        string DisplayName,
        string PhoneNumber,
        string ConcurrencyStamp
    );
}
