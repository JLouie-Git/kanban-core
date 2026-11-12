using KanbanCore.Application.Common.Validations;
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

public sealed class ReorderStatusHandler
{
    private readonly IStatusRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IBoardChangeNotifier _notifier;
    private readonly IActivityRecorder _activityRecorder;
    private readonly IKanbanUnitOfWork _unitOfWork;

    public ReorderStatusHandler(
        IStatusRepository repository,
        ICurrentUser currentUser,
        IBoardChangeNotifier notifier,
        IActivityRecorder activityRecorder,
        IKanbanUnitOfWork unitOfWork)
    {
        _repository = repository;
        _currentUser = currentUser;
        _notifier = notifier;
        _activityRecorder = activityRecorder;
        _unitOfWork = unitOfWork;
    }

    public async Task HandleAsync(Guid boardId, Guid statusId, ReorderStatusRequest request, CancellationToken ct)
    {
        ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");
        ValidationHelper.EnsureIdProvided(statusId, nameof(statusId), "Status");
        if (request.Order < 1)
            throw new ArgumentException("Order must be greater than or equal to 1.", nameof(request.Order));

        var userId = _currentUser.UserId;
        var activityId = Guid.NewGuid();
        var recorded = false;
        uint writtenVersion = 0;

        // Only the intended move is recorded; shifted positions and normalization remain internal.
        async Task<Status> ReorderStatusWithActivityAsync(CancellationToken transactionCt)
        {
            recorded = false;
            var status = await _repository.GetOwnedStatusWithBoardAsync(statusId, userId, transactionCt);
            StatusAccessChecks.EnsureStatusInActiveBoard(status, boardId);
            var result = await _repository.ReorderAsync(status, request.Order, request.Version, transactionCt);
            if (result is not null) {
                var changes = new ActivityFieldChangeRequest[] {
                    new(ActivityFieldNames.Status.Order,
                        result.PreviousOrder.ToString(CultureInfo.InvariantCulture),
                        result.NewOrder.ToString(CultureInfo.InvariantCulture)),
                    new(ActivityFieldNames.Status.StatusOrder,
                        JsonSerializer.Serialize(result.PreviousStatuses),
                        JsonSerializer.Serialize(result.NewStatuses))
                };
                _activityRecorder.Record(StatusActivity.Create(status, status.Board,
                    ActivityEventType.StatusReordered, userId, activityId, changes));
                await _unitOfWork.SaveChangesAsync(transactionCt);
                recorded = true;
            }
            writtenVersion = status.Version;
            return status;
        }

        // Verify the logical action even if later configuration or access changes.
        Task<bool> VerifyStatusReorderedAsync(CancellationToken verificationCt)
            => recorded
                ? _activityRecorder.IsRecordedAsync(activityId, verificationCt)
                : _repository.StatusVersionMatchesAsync(statusId, writtenVersion, verificationCt);

        var status = await _unitOfWork.ExecuteAsync(
            operation: ReorderStatusWithActivityAsync,
            verifySucceeded: VerifyStatusReorderedAsync,
            ct: ct);
        await _notifier.NotifyAsync(new BoardStatusesChanged(
            status.Board.ProjectId, boardId, BoardStatusChangeReasons.Reordered), CancellationToken.None);
    }
}
