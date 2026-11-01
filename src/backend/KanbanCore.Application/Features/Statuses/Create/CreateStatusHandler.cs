using KanbanCore.Application.Common.Validations;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Services;

namespace KanbanCore.Application.Features.Statuses.Create
{
    public sealed class CreateStatusHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IStatusRepository _statusRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IBoardChangeNotifier _notifier;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public CreateStatusHandler(
            IBoardRepository boardRepository,
            IStatusRepository statusRepository,
            ICurrentUser currentUser, IBoardChangeNotifier notifier,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _boardRepository = boardRepository;
            _statusRepository = statusRepository;
            _currentUser = currentUser;
            _notifier = notifier;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task<CreateStatusResponse> HandleAsync(
            Guid boardId,
            CreateStatusRequest request,
            CancellationToken ct)
        {
            ValidationHelper.EnsureIdProvided(boardId, nameof(boardId), "Board");

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Status name is required.", nameof(request.Name));

            var activityId = Guid.NewGuid();
            try {
                for (var attempt = 0; attempt < Constants.MaxStatusCreateAttempts; attempt++) {
                    try {
                        return await TryCreateAsync(boardId, name, request.Outcome, activityId, ct);
                    } catch (StatusOrderAllocationException) when (attempt < Constants.MaxStatusCreateAttempts - 1) {
                        // Retry the entire transaction with fresh access checks and status ordering.
                    }
                }
            } catch (StatusOrderAllocationException) {
                throw new ConcurrencyException("Status order was modified by another user.");
            }

            throw new InvalidOperationException("Status creation retry loop exited unexpectedly.");
        }

        private async Task<CreateStatusResponse> TryCreateAsync(
            Guid boardId,
            string name,
            StatusOutcome outcome,
            Guid activityId,
            CancellationToken ct)
        {
            var ownerId = _currentUser.UserId;

            // Reload access and context on each transaction attempt.
            async Task<(Status Status, Board Board)> CreateStatusWithActivityAsync(CancellationToken transactionCt)
            {
                var board = await _boardRepository.GetOwnedBoardWithStatusesAsync(boardId, ownerId, transactionCt);
                StatusAccessChecks.EnsureActiveBoard(board);

                var normalizedName = NameNormalizer.Normalize(name);
                if (board.Statuses.Any(status => status.NormalizedName == normalizedName))
                    throw new ConflictException("Status name already exists.");

                var status = board.AddStatus(name, outcome);

                await _statusRepository.AddAsync(status, transactionCt);
                await _statusRepository.SaveChangesAsync(transactionCt);
                var changes = new ActivityFieldChangeRequest[] {
                    new(ActivityFieldNames.Status.Name, null, status.Name),
                    new(ActivityFieldNames.Status.Outcome, null, status.Outcome.ToString()),
                    new(ActivityFieldNames.Status.Order, null, status.Order.ToString(System.Globalization.CultureInfo.InvariantCulture))
                };
                _activityRecorder.Record(StatusActivity.Create(status, board, ActivityEventType.StatusCreated, ownerId, activityId, changes));
                await _unitOfWork.SaveChangesAsync(transactionCt);
                return (status, board);
            }

            // The exact history record proves the status and its allocated order committed together.
            Task<bool> VerifyStatusCreatedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var (status, board) = await _unitOfWork.ExecuteAsync(
                operation: CreateStatusWithActivityAsync,
                verifySucceeded: VerifyStatusCreatedAsync,
                ct: ct);
            var notification = new BoardStatusesChanged(
                ProjectId: board.ProjectId,
                BoardId: boardId,
                Reason: BoardStatusChangeReasons.Created);

            await _notifier.NotifyAsync(notification, CancellationToken.None);

            return new CreateStatusResponse(
                status.Id,
                status.BoardId,
                status.Name,
                status.Version,
                status.IsActive,
                status.Outcome,
                status.Order);
        }
    }
}
