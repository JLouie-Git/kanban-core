using System.Text.Json.Serialization;

namespace KanbanCore.Application.Features.Auth.Common
{
    public sealed record AuthResponse(
        string Token,
        DateTime ExpiresAt,
        [property: JsonIgnore] string? RefreshToken = null,
        [property: JsonIgnore] string? SecurityStamp = null)
    {
        public override string ToString() => $"{nameof(AuthResponse)} {{ [REDACTED] }}";
    }
}
