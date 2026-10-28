using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using System.Globalization;
using System.Text.Json;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Statuses.Reorder;

public sealed class ReorderStatusHandler(IStatusRepository repository, ICurrentUser currentUser,
    IBoardChangeNotifier notifier, IActivityRecorder activityRecorder, IKanbanUnitOfWork unitOfWork)
{
    public async Task HandleAsync(Guid boardId, Guid statusId, ReorderStatusRequest request, CancellationToken ct)
    {
        if (boardId == Guid.Empty)
            throw new ArgumentException("Board ID is required.", nameof(boardId));
        if (statusId == Guid.Empty)
            throw new ArgumentException("Status ID is required.", nameof(statusId));
        if (request.Order < 1)
            throw new ArgumentException("Order must be greater than or equal to 1.", nameof(request.Order));

        var userId = currentUser.UserId;
        var activityId = Guid.NewGuid();
        var recorded = false;
        uint writtenVersion = 0;

        // Only the intended move is recorded; shifted positions and normalization remain internal.
        async Task<Status> ReorderStatusWithActivityAsync(CancellationToken transactionCt)
        {
            recorded = false;
            var status = await repository.GetOwnedStatusWithBoardAsync(statusId, userId, transactionCt);
            StatusAccessChecks.EnsureStatusInActiveBoard(status, boardId);
            var result = await repository.ReorderAsync(status, request.Order, request.Version, transactionCt);
            if (result is not null) {
                var changes = new ActivityFieldChangeRequest[] {
                    new(ActivityFieldNames.Status.Order,
                        result.PreviousOrder.ToString(CultureInfo.InvariantCulture),
                        result.NewOrder.ToString(CultureInfo.InvariantCulture)),
                    new(ActivityFieldNames.Status.StatusOrder,
                        JsonSerializer.Serialize(result.PreviousStatuses),
                        JsonSerializer.Serialize(result.NewStatuses))
                };
                activityRecorder.Record(StatusActivity.Create(status, status.Board,
                    ActivityEventType.StatusReordered, userId, activityId, changes));
                await unitOfWork.SaveChangesAsync(transactionCt);
                recorded = true;
            }
            writtenVersion = status.Version;
            return status;
        }

        // Verify the logical action even if later configuration or access changes.
        Task<bool> VerifyStatusReorderedAsync(CancellationToken verificationCt)
            => recorded
                ? activityRecorder.IsRecordedAsync(activityId, verificationCt)
                : repository.StatusVersionMatchesAsync(statusId, writtenVersion, verificationCt);

        var status = await unitOfWork.ExecuteAsync(
            operation: ReorderStatusWithActivityAsync,
            verifySucceeded: VerifyStatusReorderedAsync,
            ct: ct);
        await notifier.NotifyAsync(new BoardStatusesChanged(
            status.Board.ProjectId, boardId, BoardStatusChangeReasons.Reordered), CancellationToken.None);
    }
}
