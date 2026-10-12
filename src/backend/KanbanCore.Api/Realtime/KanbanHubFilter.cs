using KanbanCore.Api.Auth;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Realtime;

public sealed class KanbanHubFilter(ActiveUserTokenValidator validator, ILogger<KanbanHubFilter> logger) : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try {
            await validator.ValidateAsync(invocationContext.Context.User!);
            return await next(invocationContext);
        } catch (UnauthorizedAccessException) {
            invocationContext.Context.Abort();
            logger.LogWarning("Kanban invocation authentication rejected {ConnectionId}", invocationContext.Context.ConnectionId);
            throw new HubException("Connection authorization unavailable.");
        } catch (HubException) {
            throw;
        } catch (Exception exception) {
            logger.LogError("Kanban invocation failed {Method} {ConnectionId} {ErrorType}",
                invocationContext.HubMethodName, invocationContext.Context.ConnectionId, exception.GetType().Name);
            throw new HubException("Realtime operation unavailable.");
        }
    }
}
