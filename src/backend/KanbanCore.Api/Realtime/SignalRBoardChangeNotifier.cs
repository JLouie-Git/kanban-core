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
    private const int MaxConcurrentDeliveries = 10;
    private static readonly TimeSpan RecipientDeliveryTimeout = TimeSpan.FromSeconds(10);

    public async Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
    {
        try {
            using var deliverySlots = new SemaphoreSlim(MaxConcurrentDeliveries, MaxConcurrentDeliveries);
            using var authorizationGate = new SemaphoreSlim(1, 1);
            var deliveries = new List<Task>();
            try {
                foreach (var subscription in subscriptions.ForBoard(notification.BoardId)) {
                    ct.ThrowIfCancellationRequested();
                    // Start delivery without waiting for this client's transport to finish.
                    deliveries.Add(DeliverToSubscriptionAsync(notification, subscription, deliverySlots, authorizationGate, ct));
                }
            } finally {
                // Drain every started operation before disposing its gate or the request scope.
                await Task.WhenAll(deliveries);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception exception) {
            // Best-effort delivery must not turn a committed REST mutation into an apparent failure.
            logger.LogError("Kanban notification failed {BoardId} {EventId} {ErrorType}",
                notification.BoardId, notification.EventId, exception.GetType().Name);
        }
    }

    private async Task DeliverToSubscriptionAsync(
        BoardResourceChanged notification,
        BoardSubscription subscription,
        SemaphoreSlim deliverySlots,
        SemaphoreSlim authorizationGate,
        CancellationToken ct)
    {
        try {
            await deliverySlots.WaitAsync(ct);
            try {
                using var deliveryDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deliveryDeadline.CancelAfter(RecipientDeliveryTimeout);
                try {
                    if (subscriptions.Get(subscription.ConnectionId) != subscription) 
                        return;
                    
                    var canReadBoard = await CanReadBoardAsync(subscription, authorizationGate, deliveryDeadline.Token);
                    deliveryDeadline.Token.ThrowIfCancellationRequested();
                    
                    if (!canReadBoard)
                        await RevokeSubscriptionAsync(subscription, deliveryDeadline.Token);
                    else
                        await SendNotificationAsync(notification, subscription, deliveryDeadline.Token);
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                    throw;
                } catch (OperationCanceledException) when (deliveryDeadline.IsCancellationRequested) {
                    logger.LogWarning("Kanban notification recipient timed out {BoardId} {EventId} {ConnectionId}",
                        notification.BoardId, notification.EventId, subscription.ConnectionId);
                }
            } finally {
                deliverySlots.Release();
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception exception) {
            LogRecipientFailure(notification, subscription, exception);
        }
    }

    private async Task<bool> CanReadBoardAsync(
        BoardSubscription subscription, SemaphoreSlim authorizationGate, CancellationToken ct)
    {
        // These services share a scoped DbContext; serialize checks even though sends run independently.
        await authorizationGate.WaitAsync(ct);
        try {
            await validator.ValidateAsync(subscription.Principal);
            ct.ThrowIfCancellationRequested();
            await boardAccess.EnsureCanReadBoardAsync(subscription.BoardId,
                subscription.Principal.FindFirstValue(ClaimTypes.NameIdentifier)!,
                "Board subscription unavailable.", ct);
            return true;
        } catch (Exception exception) when (exception is ExpectedApplicationException or UnauthorizedAccessException) {
            return false;
        } finally {
            authorizationGate.Release();
        }
    }

    private async Task SendNotificationAsync(
        BoardResourceChanged notification, BoardSubscription subscription, CancellationToken ct)
    {
        async Task SendIfCurrentAsync() {
            if (subscriptions.Get(subscription.ConnectionId) != subscription) return;
            await hub.Clients.Client(subscription.ConnectionId).SendAsync(KanbanHub.ChangedEvent, notification, ct);
        }

        await subscriptions.ExecuteAsync(
            connectionId: subscription.ConnectionId,
            operation: SendIfCurrentAsync,
            ct: ct);
    }

    private async Task RevokeSubscriptionAsync(BoardSubscription subscription, CancellationToken ct)
    {
        async Task RevokeIfCurrentAsync() {
            if (subscriptions.Get(subscription.ConnectionId) != subscription) return;
            await hub.Groups.RemoveFromGroupAsync(subscription.ConnectionId, KanbanHub.BoardGroup(subscription.BoardId), ct);
            subscriptions.Remove(subscription);
            await hub.Clients.Client(subscription.ConnectionId)
                .SendAsync(KanbanHub.SubscriptionRevokedEvent, subscription.BoardId, ct);
            logger.LogInformation("Kanban board subscription revoked {BoardId} {ConnectionId}",
                subscription.BoardId, subscription.ConnectionId);
        }

        await subscriptions.ExecuteAsync(
            connectionId: subscription.ConnectionId,
            operation: RevokeIfCurrentAsync,
            ct: ct);
    }

    private void LogRecipientFailure(
        BoardResourceChanged notification, BoardSubscription subscription, Exception exception)
    {
        logger.LogError("Kanban notification recipient failed {BoardId} {EventId} {ConnectionId} {ErrorType}",
            notification.BoardId, notification.EventId, subscription.ConnectionId, exception.GetType().Name);
    }
}
