using KanbanCore.Application.Features.Boards.Common;
using System.Security.Claims;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Realtime;

[Authorize]
public sealed class KanbanHub : Hub
{
    public const string Endpoint = "/api/hubs/kanban";
    public const string ChangedEvent = "BoardResourceChanged";
    public const string CommentsChangedEvent = "TaskCommentsChanged";
    public const string TasksChangedEvent = "BoardTasksChanged";
    public const string StatusesChangedEvent = "BoardStatusesChanged";
    public const string ColumnsChangedEvent = "BoardColumnsChanged";
    public const string SubscriptionRevokedEvent = "BoardSubscriptionRevoked";

    private readonly IBoardReadAccessService _boardAccess;
    private readonly BoardSubscriptions _subscriptions;
    private readonly ILogger<KanbanHub> _logger;

    public KanbanHub(
        IBoardReadAccessService boardAccess,
        BoardSubscriptions subscriptions,
        ILogger<KanbanHub> logger)
    {
        _boardAccess = boardAccess;
        _subscriptions = subscriptions;
        _logger = logger;
    }

    public static string BoardGroup(Guid boardId) => $"board:{boardId:D}";

    public override Task OnConnectedAsync()
    {
        _subscriptions.Register(Context.ConnectionId);
        _logger.LogInformation("Kanban connection established {ConnectionId}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public Task JoinBoard(Guid boardId)
    {
        return _subscriptions.ExecuteAsync(
            connectionId: Context.ConnectionId,
            operation: () => JoinBoardCoreAsync(boardId),
            ct: Context.ConnectionAborted);
    }

    public Task LeaveBoard(Guid boardId)
    {
        return _subscriptions.ExecuteAsync(
            connectionId: Context.ConnectionId,
            operation: () => LeaveBoardCoreAsync(boardId),
            ct: Context.ConnectionAborted);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await _subscriptions.ExecuteAsync(
            connectionId: Context.ConnectionId,
            operation: () =>
            {
                _subscriptions.Remove(Context.ConnectionId);
                return Task.CompletedTask;
            });
        // Exception messages may contain transport URLs or credentials; log only the type.
        _logger.LogInformation("Kanban connection closed {ConnectionId} {ErrorType}",
            Context.ConnectionId, exception?.GetType().Name);
        await base.OnDisconnectedAsync(exception);
    }

    private async Task JoinBoardCoreAsync(Guid boardId)
    {
        try {
            var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                throw new HubException("Board subscription unavailable.");

            await _boardAccess.EnsureCanReadBoardAsync(
                boardId, userId, "Board subscription unavailable.", Context.ConnectionAborted);

            var previous = _subscriptions.Get(Context.ConnectionId);
            if (previous is not null && previous.BoardId != boardId)
                await LeaveBoardCoreAsync(previous.BoardId);

            await Groups.AddToGroupAsync(Context.ConnectionId, BoardGroup(boardId), Context.ConnectionAborted);
            _subscriptions.Set(Context.ConnectionId, boardId, Context.User!);
            _logger.LogInformation("Kanban board joined {BoardId} {ConnectionId}", boardId, Context.ConnectionId);
        } catch (ExpectedApplicationException) {
            var subscription = _subscriptions.Get(Context.ConnectionId);
            if (subscription?.BoardId == boardId)
                await LeaveBoardCoreAsync(boardId);
            _logger.LogWarning("Kanban board join rejected {BoardId} {ConnectionId}", boardId, Context.ConnectionId);
            throw new HubException("Board subscription unavailable.");
        } catch (Exception exception) {
            _logger.LogError("Kanban board join failed {BoardId} {ConnectionId} {ErrorType}",
                boardId, Context.ConnectionId, exception.GetType().Name);
            throw new HubException("Board subscription unavailable.");
        }
    }

    private async Task LeaveBoardCoreAsync(Guid boardId)
    {
        try {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, BoardGroup(boardId), Context.ConnectionAborted);
            var subscription = _subscriptions.Get(Context.ConnectionId);
            if (subscription?.BoardId == boardId)
                _subscriptions.Remove(subscription);
            _logger.LogInformation("Kanban board left {BoardId} {ConnectionId}", boardId, Context.ConnectionId);
        } catch (Exception exception) {
            _logger.LogError("Kanban board leave failed {BoardId} {ConnectionId} {ErrorType}",
                boardId, Context.ConnectionId, exception.GetType().Name);
            throw new HubException("Board subscription unavailable.");
        }
    }
}
