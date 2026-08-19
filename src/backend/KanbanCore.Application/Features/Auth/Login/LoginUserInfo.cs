namespace KanbanCore.Application.Features.Auth.Login
{
    public sealed record LoginUserInfo(
        string Id,
        string Email,
        string UserName,
        string SecurityStamp);
}
