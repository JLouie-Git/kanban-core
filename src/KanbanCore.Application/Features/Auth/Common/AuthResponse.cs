namespace KanbanCore.Application.Features.Auth.Common
{
    public sealed record AuthResponse(string Token, DateTime ExpiresAt);
}
