using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Boards.Update
{
    public sealed class UpdateBoardHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public UpdateBoardHandler(
            IBoardRepository boardRepository,
            IProjectRepository projectRepository,
            ICurrentUser currentUser,
            IActivityRecorder activityRecorder,
            IKanbanUnitOfWork unitOfWork)
        {
            _boardRepository = boardRepository;
            _projectRepository = projectRepository;
            _currentUser = currentUser;
            _activityRecorder = activityRecorder;
            _unitOfWork = unitOfWork;
        }

        public async Task HandleAsync(
            Guid projectId,
            Guid boardId,
            UpdateBoardRequest request,
            CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var userId = _currentUser.UserId;
            var name = request.Name?.Trim();
            var description = request.Description?.Trim();

            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Board name is required.", nameof(request.Name));

            request = request with {
                StartDate = BoardActivityValues.NormalizeDate(request.StartDate),
                EndDate = BoardActivityValues.NormalizeDate(request.EndDate)
            };

            var activityId = Guid.NewGuid();

            // Recheck ownership and reload historical context on every transaction attempt.
            async Task<Board> UpdateBoardWithActivityAsync(CancellationToken transactionCt)
            {
                var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, userId, transactionCt);
                BoardAccessChecks.EnsureActiveOwnedProject(project);

                var board = await _boardRepository.GetByIdForProjectAsync(projectId, boardId, transactionCt);
                if (board is null)
                    throw new NotFoundException("Board not found.");

                EnsureBoardStartDateIsNotNewlyOutsideLeeway(board, request.StartDate);

                if (HasNoChanges(board, name, description, request.StartDate, request.EndDate))
                    throw new InvalidInputException("No changes detected.");

                var nameExists = await _boardRepository.BoardNameExistsAsync(projectId, name, boardId, transactionCt);
                if (nameExists)
                    throw new ConflictException("Board name already exists.");

                _boardRepository.SetOriginalXmin(board, request.Version);

                var changes = new List<ActivityFieldChangeRequest>();
                AddChange(changes, ActivityFieldNames.Board.Name, board.Name, name);
                AddChange(changes, ActivityFieldNames.Board.Description, board.Description, description);
                AddChange(
                    changes,
                    ActivityFieldNames.Board.StartDate,
                    BoardActivityValues.FormatDate(board.StartDate),
                    BoardActivityValues.FormatDate(request.StartDate));
                AddChange(
                    changes,
                    ActivityFieldNames.Board.EndDate,
                    BoardActivityValues.FormatDate(board.EndDate),
                    BoardActivityValues.FormatDate(request.EndDate));

                board.UpdateInfo(name, description, request.StartDate, request.EndDate);

                var snapshot = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
                _activityRecorder.Record(new RecordActivityRequest(
                    ActivityEventType.BoardUpdated,
                    snapshot,
                    userId,
                    Project: new ActivityEntitySnapshot(project.Id.ToString(), project.Name),
                    Board: snapshot,
                    FieldChanges: changes,
                    ActivityId: activityId));

                // Preserve repository conflict translation while saving history in the same transaction.
                await _boardRepository.SaveChangesAsync(transactionCt);
                return board;
            }

            // The exact activity proves a commit even if access or board state changes afterward.
            Task<bool> VerifyBoardOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            await _unitOfWork.ExecuteAsync(
                operation: UpdateBoardWithActivityAsync,
                verifySucceeded: VerifyBoardOperationCommittedAsync,
                ct: ct);
        }

        private static void AddChange(
            List<ActivityFieldChangeRequest> changes,
            string fieldName,
            string? oldValue,
            string? newValue)
        {
            if (oldValue != newValue)
                changes.Add(new(fieldName, oldValue, newValue));
        }

        private static bool HasNoChanges(
            Board board,
            string name,
            string? description,
            DateTime? startDate,
            DateTime? endDate)
        {
            return board.Name == name &&
                board.Description == description &&
                board.StartDate == startDate &&
                board.EndDate == endDate;
        }

        private static void EnsureBoardStartDateIsNotNewlyOutsideLeeway(Board board, DateTime? startDate)
        {
            var oldestAllowedStartDate = DateTime.UtcNow.Date.AddMonths(-1);

            if (IsNewDateOutsideLeeway(startDate, board.StartDate, oldestAllowedStartDate))
                throw new ArgumentException("StartDate cannot be more than one month before today.", nameof(UpdateBoardRequest.StartDate));
        }

        private static bool IsNewDateOutsideLeeway(DateTime? requestedDate, DateTime? currentDate, DateTime oldestAllowedDate)
        {
            if (!requestedDate.HasValue || requestedDate.Value.Date >= oldestAllowedDate)
                return false;

            return !currentDate.HasValue || requestedDate.Value.Date != currentDate.Value.Date;
        }
    }
}
