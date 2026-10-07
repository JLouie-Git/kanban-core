using System.Security.Claims;
using KanbanCore.Api.Auth;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Realtime;

public sealed class SignalRBoardChangeNotifier(
    IHubContext<KanbanHub> hub,
    BoardSubscriptions subscriptions,
    IBoardReadAccessService boardAccess,
    ActiveUserTokenValidator validator,
    ILogger<SignalRBoardChangeNotifier> logger) : IBoardChangeNotifier
{
    public async Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
    {
        try {
            // Group membership is routing only. Recheck credentials and access before delivery.
            foreach (var subscription in subscriptions.ForBoard(notification.BoardId)) {
                try {
                    await validator.ValidateAsync(subscription.Principal);
                    await boardAccess.EnsureCanReadBoardAsync(notification.BoardId,
                        subscription.Principal.FindFirstValue(ClaimTypes.NameIdentifier)!,
                        "Board subscription unavailable.", ct);
                    await subscriptions.ExecuteAsync(subscription.ConnectionId, async () => {
                        if (subscriptions.Get(subscription.ConnectionId) != subscription) return;
                        await hub.Clients.Client(subscription.ConnectionId).SendAsync(KanbanHub.ChangedEvent, notification, ct);
                    }, ct);
                } catch (Exception exception) when (exception is ExpectedApplicationException or UnauthorizedAccessException) {
                    await subscriptions.ExecuteAsync(subscription.ConnectionId, async () =>
                    {
                        if (subscriptions.Get(subscription.ConnectionId) != subscription) return;
                        await hub.Groups.RemoveFromGroupAsync(subscription.ConnectionId, KanbanHub.BoardGroup(notification.BoardId), ct);
                        subscriptions.Remove(subscription);
                        await hub.Clients.Client(subscription.ConnectionId)
                            .SendAsync(KanbanHub.SubscriptionRevokedEvent, notification.BoardId, ct);
                        logger.LogInformation("Kanban board subscription revoked {BoardId} {ConnectionId}",
                            notification.BoardId, subscription.ConnectionId);
                    }, ct);
                }
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception exception) {
            // Best-effort delivery must not turn a committed REST mutation into an apparent failure.
            logger.LogError("Kanban notification failed {BoardId} {EventId} {ErrorType}",
                notification.BoardId, notification.EventId, exception.GetType().Name);
        }
    }
}
