using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Application.Features.Statuses.Common;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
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
            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var name = request.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Status name is required.", nameof(request.Name));

            var ownerId = _currentUser.UserId;
            var activityId = Guid.NewGuid();

            // Reload access and context on each transaction attempt.
            async Task<(Status Status, Board Board)> CreateStatusWithActivityAsync(CancellationToken transactionCt)
            {
                var board = await _boardRepository.GetOwnedBoardWithStatusesAsync(boardId, ownerId, transactionCt);
                StatusAccessChecks.EnsureActiveBoard(board);

                var normalizedName = NameNormalizer.Normalize(name);
                if (board.Statuses.Any(status => status.NormalizedName == normalizedName))
                    throw new ConflictException("Status name already exists.");

                var status = board.AddStatus(name, request.Outcome);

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
