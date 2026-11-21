using KanbanCore.Application.Features.Boards.Common;
using System.Security.Claims;
using KanbanCore.Api.Auth;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Boards;
using KanbanCore.Application.Features.Columns;
using KanbanCore.Application.Features.Statuses;
using KanbanCore.Application.Features.Tasks;
using KanbanCore.Application.Features.TaskComments;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Realtime;

public sealed class SignalRBoardChangeNotifier : IBoardChangeNotifier,
    IBoardNotificationDelivery<TaskCommentsChanged>,
    IBoardNotificationDelivery<BoardTasksChanged>,
    IBoardNotificationDelivery<BoardColumnsChanged>,
    IBoardNotificationDelivery<BoardStatusesChanged>,
    IDisposable
{
    private const int MaxConcurrentDeliveries = 10;
    private static readonly TimeSpan RecipientDeliveryTimeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _authorizationGate = new(1, 1);

    private readonly IHubContext<KanbanHub> _hub;
    private readonly BoardSubscriptions _subscriptions;
    private readonly IBoardReadAccessService _boardAccess;
    private readonly ActiveUserTokenValidator _validator;
    private readonly ILogger<SignalRBoardChangeNotifier> _logger;

    public SignalRBoardChangeNotifier(
        IHubContext<KanbanHub> hub,
        BoardSubscriptions subscriptions,
        IBoardReadAccessService boardAccess,
        ActiveUserTokenValidator validator,
        ILogger<SignalRBoardChangeNotifier> logger)
    {
        _hub = hub;
        _subscriptions = subscriptions;
        _boardAccess = boardAccess;
        _validator = validator;
        _logger = logger;
    }

    public Task NotifyAsync(BoardResourceChanged notification, CancellationToken ct = default)
        => NotifyCoreAsync(notification, KanbanHub.ChangedEvent, notification, ct);

    public Task NotifyAsync(BoardColumnsChanged notification, CancellationToken ct = default)
        => NotifyConfigurationAsync(notification, KanbanHub.ColumnsChangedEvent, "column", notification.Reason, ct);

    public Task NotifyAsync(BoardTasksChanged notification, CancellationToken ct = default)
        => NotifyConfigurationAsync(notification, KanbanHub.TasksChangedEvent, "task", notification.Reason, ct);

    public Task NotifyAsync(BoardStatusesChanged notification, CancellationToken ct = default)
        => NotifyConfigurationAsync(notification, KanbanHub.StatusesChangedEvent, "status", notification.Reason, ct);

    public Task NotifyAsync(TaskCommentsChanged notification, CancellationToken ct = default)
        => NotifyConfigurationAsync(notification, KanbanHub.CommentsChangedEvent, "comment", notification.Reason, ct);

    public void Dispose()
    {
        _authorizationGate.Dispose();
    }

    private Task NotifyConfigurationAsync<TNotification>(
        TNotification notification,
        string eventName,
        string resourceType,
        string reason,
        CancellationToken ct)
        where TNotification : class, IBoardChangeNotification
    {
        var deliveryMetadata = new BoardResourceChanged(
            EventId: Guid.NewGuid(),
            BoardId: notification.BoardId,
            ResourceType: resourceType,
            ResourceId: null,
            ChangeType: reason,
            OccurredAt: DateTimeOffset.UtcNow);

        return NotifyCoreAsync(deliveryMetadata, eventName, notification, ct);
    }

    private async Task NotifyCoreAsync(
        BoardResourceChanged notification,
        string eventName,
        object payload,
        CancellationToken ct)
    {
        try {
            using var deliverySlots = new SemaphoreSlim(MaxConcurrentDeliveries, MaxConcurrentDeliveries);
            var deliveries = new List<Task>();
            try {
                foreach (var subscription in _subscriptions.ForBoard(notification.BoardId)) {
                    ct.ThrowIfCancellationRequested();
                    // Start delivery without waiting for this client's transport to finish.
                    deliveries.Add(DeliverToSubscriptionAsync(
                        notification, subscription, deliverySlots, eventName, payload, ct));
                }
            } finally {
                // Drain every started operation before disposing its gate or the request scope.
                await Task.WhenAll(deliveries);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        } catch (Exception exception) {
            // Best-effort delivery must not turn a committed REST mutation into an apparent failure.
            _logger.LogError("Kanban notification failed {BoardId} {EventId} {ErrorType}",
                notification.BoardId, notification.EventId, exception.GetType().Name);
        }
    }

    private async Task DeliverToSubscriptionAsync(
        BoardResourceChanged notification,
        BoardSubscription subscription,
        SemaphoreSlim deliverySlots,
        string eventName,
        object payload,
        CancellationToken ct)
    {
        try {
            await deliverySlots.WaitAsync(ct);
            try {
                using var deliveryDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deliveryDeadline.CancelAfter(RecipientDeliveryTimeout);
                try {
                    if (_subscriptions.Get(subscription.ConnectionId) != subscription)
                        return;

                    var canReadBoard = await CanReadBoardAsync(subscription, deliveryDeadline.Token);
                    deliveryDeadline.Token.ThrowIfCancellationRequested();

                    if (!canReadBoard)
                        await RevokeSubscriptionAsync(subscription, deliveryDeadline.Token);
                    else
                        await SendNotificationAsync(subscription, eventName, payload, deliveryDeadline.Token);
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                    throw;
                } catch (OperationCanceledException) when (deliveryDeadline.IsCancellationRequested) {
                    _logger.LogWarning("Kanban notification recipient timed out {BoardId} {EventId} {ConnectionId}",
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
        BoardSubscription subscription,
        CancellationToken ct)
    {
        // Concurrent publications on this notifier share a DbContext as well as this gate.
        await _authorizationGate.WaitAsync(ct);
        try {
            await _validator.ValidateAsync(subscription.Principal);
            ct.ThrowIfCancellationRequested();
            await _boardAccess.EnsureCanReadBoardAsync(
                subscription.BoardId,
                subscription.Principal.FindFirstValue(ClaimTypes.NameIdentifier)!,
                "Board subscription unavailable.",
                ct);
            return true;
        } catch (Exception exception) when (exception is ExpectedApplicationException or UnauthorizedAccessException) {
            return false;
        } finally {
            _authorizationGate.Release();
        }
    }

    private async Task SendNotificationAsync(
        BoardSubscription subscription,
        string eventName,
        object payload,
        CancellationToken ct)
    {
        await _subscriptions.ExecuteAsync(
            connectionId: subscription.ConnectionId,
            operation: async () =>
            {
                if (_subscriptions.Get(subscription.ConnectionId) != subscription) return;
                await _hub.Clients.Client(subscription.ConnectionId).SendAsync(eventName, payload, ct);
            },
            ct: ct);
    }

    private async Task RevokeSubscriptionAsync(BoardSubscription subscription, CancellationToken ct)
    {
        await _subscriptions.ExecuteAsync(
            connectionId: subscription.ConnectionId,
            operation: async () =>
            {
                if (_subscriptions.Get(subscription.ConnectionId) != subscription) return;
                await _hub.Groups.RemoveFromGroupAsync(
                    subscription.ConnectionId, KanbanHub.BoardGroup(subscription.BoardId), ct);
                _subscriptions.Remove(subscription);
                await _hub.Clients.Client(subscription.ConnectionId)
                    .SendAsync(KanbanHub.SubscriptionRevokedEvent, subscription.BoardId, ct);
                _logger.LogInformation("Kanban board subscription revoked {BoardId} {ConnectionId}",
                    subscription.BoardId, subscription.ConnectionId);
            },
            ct: ct);
    }

    private void LogRecipientFailure(
        BoardResourceChanged notification,
        BoardSubscription subscription,
        Exception exception)
    {
        _logger.LogError("Kanban notification recipient failed {BoardId} {EventId} {ConnectionId} {ErrorType}",
            notification.BoardId, notification.EventId, subscription.ConnectionId, exception.GetType().Name);
    }
}
