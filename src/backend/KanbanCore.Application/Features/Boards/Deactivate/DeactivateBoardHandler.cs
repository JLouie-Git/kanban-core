using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Constants;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Boards.Deactivate
{
    public sealed class DeactivateBoardHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public DeactivateBoardHandler(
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

        public async Task HandleAsync(Guid projectId, Guid boardId, uint version, CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            if (boardId == Guid.Empty)
                throw new ArgumentException("Board ID is required.", nameof(boardId));

            var userId = _currentUser.UserId;

            var activityId = Guid.NewGuid();

            // Recheck ownership and reload historical context on every transaction attempt.
            async Task<Board> DeactivateBoardWithActivityAsync(CancellationToken transactionCt)
            {
                var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, userId, transactionCt);
                BoardAccessChecks.EnsureActiveOwnedProject(project);

                var board = await _boardRepository.GetByIdForProjectAsync(projectId, boardId, transactionCt);
                if (board is null)
                    throw new NotFoundException("Board not found.");

                if (!board.IsActive)
                    throw new ConflictException("Board is inactive.");

                _boardRepository.SetOriginalXmin(board, version);

                board.Deactivate();

                var snapshot = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
                _activityRecorder.Record(new RecordActivityRequest(
                    ActivityEventType.BoardDeactivated,
                    snapshot,
                    userId,
                    Project: new ActivityEntitySnapshot(project.Id.ToString(), project.Name),
                    Board: snapshot,
                    FieldChanges: [new(ActivityFieldNames.Common.IsActive, bool.TrueString, bool.FalseString)],
                    ActivityId: activityId));

                // Preserve repository conflict translation while saving history in the same transaction.
                await _boardRepository.SaveChangesAsync(transactionCt);
                return board;
            }

            // The exact activity proves a commit even if access or board state changes afterward.
            Task<bool> VerifyBoardOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            await _unitOfWork.ExecuteAsync(
                operation: DeactivateBoardWithActivityAsync,
                verifySucceeded: VerifyBoardOperationCommittedAsync,
                ct: ct);
        }
    }
}
