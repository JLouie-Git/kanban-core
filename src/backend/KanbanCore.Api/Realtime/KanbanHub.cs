using System.Security.Claims;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Realtime;

[Authorize]
public sealed class KanbanHub(
    IBoardReadAccessService boardAccess,
    BoardSubscriptions subscriptions,
    ILogger<KanbanHub> logger) : Hub
{
    public const string Endpoint = "/api/hubs/kanban";
    public const string ChangedEvent = "BoardResourceChanged";
    public const string SubscriptionRevokedEvent = "BoardSubscriptionRevoked";
    public static string BoardGroup(Guid boardId) => $"board:{boardId:D}";

    public override async Task OnConnectedAsync()
    {
        logger.LogInformation("Kanban connection established {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public async Task JoinBoard(Guid boardId)
    {
        try {
            var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                throw new HubException("Board subscription unavailable.");

            await boardAccess.EnsureCanReadBoardAsync(
                boardId, userId, "Board subscription unavailable.", Context.ConnectionAborted);

            var previous = subscriptions.Get(Context.ConnectionId);
            if (previous is not null && previous.BoardId != boardId)
                await LeaveBoard(previous.BoardId);

            await Groups.AddToGroupAsync(Context.ConnectionId, BoardGroup(boardId), Context.ConnectionAborted);
            subscriptions.Set(Context.ConnectionId, boardId, Context.User!);
            logger.LogInformation("Kanban board joined {BoardId} {ConnectionId}", boardId, Context.ConnectionId);
        } catch (ExpectedApplicationException) {
            var subscription = subscriptions.Get(Context.ConnectionId);
            if (subscription?.BoardId == boardId)
                await LeaveBoard(boardId);
            logger.LogWarning("Kanban board join rejected {BoardId} {ConnectionId}", boardId, Context.ConnectionId);
            throw new HubException("Board subscription unavailable.");
        } catch (Exception exception) {
            logger.LogError("Kanban board join failed {BoardId} {ConnectionId} {ErrorType}",
                boardId, Context.ConnectionId, exception.GetType().Name);
            throw new HubException("Board subscription unavailable.");
        }
    }

    public async Task LeaveBoard(Guid boardId)
    {
        try
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, BoardGroup(boardId), Context.ConnectionAborted);
            var subscription = subscriptions.Get(Context.ConnectionId);
            if (subscription?.BoardId == boardId)
                subscriptions.Remove(subscription);
            logger.LogInformation("Kanban board left {BoardId} {ConnectionId}", boardId, Context.ConnectionId);
        }
        catch (Exception exception)
        {
            logger.LogError("Kanban board leave failed {BoardId} {ConnectionId} {ErrorType}",
                boardId, Context.ConnectionId, exception.GetType().Name);
            throw new HubException("Board subscription unavailable.");
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        subscriptions.Remove(Context.ConnectionId);
        // Exception messages may contain transport URLs or credentials; log only the type.
        logger.LogInformation("Kanban connection closed {ConnectionId} {ErrorType}",
            Context.ConnectionId, exception?.GetType().Name);
        await base.OnDisconnectedAsync(exception);
    }
}
