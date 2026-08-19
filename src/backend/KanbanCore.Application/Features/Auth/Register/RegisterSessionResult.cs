using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Application.Features.Auth.Register
{
    public sealed record RegisterSessionResult(AuthResponse Auth, string RefreshToken);
}
