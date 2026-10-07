using System.Security.Claims;

namespace KanbanCore.Api.Realtime;

// Server-side transport state; it is not an Application DTO or an access grant.
public sealed record BoardSubscription(string ConnectionId, Guid BoardId, ClaimsPrincipal Principal)
{
    public Guid Generation { get; } = Guid.NewGuid();
}
