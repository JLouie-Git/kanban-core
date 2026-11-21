using KanbanCore.Api.Auth;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Realtime;

public sealed class KanbanHubFilter : IHubFilter
{
    private readonly ActiveUserTokenValidator _validator;
    private readonly ILogger<KanbanHubFilter> _logger;

    public KanbanHubFilter(ActiveUserTokenValidator validator, ILogger<KanbanHubFilter> logger)
    {
        _validator = validator;
        _logger = logger;
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try {
            await _validator.ValidateAsync(invocationContext.Context.User!);
            return await next(invocationContext);
        } catch (UnauthorizedAccessException) {
            invocationContext.Context.Abort();
            _logger.LogWarning("Kanban invocation authentication rejected {ConnectionId}", invocationContext.Context.ConnectionId);
            throw new HubException("Connection authorization unavailable.");
        } catch (HubException) {
            throw;
        } catch (Exception exception) {
            _logger.LogError("Kanban invocation failed {Method} {ConnectionId} {ErrorType}",
                invocationContext.HubMethodName, invocationContext.Context.ConnectionId, exception.GetType().Name);
            throw new HubException("Realtime operation unavailable.");
        }
    }
}
