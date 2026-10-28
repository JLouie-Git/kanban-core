using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Application.Features.Boards.Common;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Boards.Create
{
    public sealed class CreateBoardHandler
    {
        private readonly IBoardRepository _boardRepository;
        private readonly IProjectRepository _projectRepository;
        private readonly ICurrentUser _currentUser;
        private readonly IActivityRecorder _activityRecorder;
        private readonly IKanbanUnitOfWork _unitOfWork;

        public CreateBoardHandler(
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

        public async Task<CreateBoardResponse> HandleAsync(
            Guid projectId,
            CreateBoardRequest request,
            CancellationToken ct)
        {
            if (projectId == Guid.Empty)
                throw new ArgumentException("Project ID is required.", nameof(projectId));

            var ownerId = _currentUser.UserId;
            var name = request.Name?.Trim();
            var description = request.Description?.Trim();

            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Board name is required.", nameof(request.Name));

            request = request with {
                StartDate = BoardActivityValues.NormalizeDate(request.StartDate),
                EndDate = BoardActivityValues.NormalizeDate(request.EndDate)
            };

            var activityId = Guid.NewGuid();
            Board? board = null;

            // Recheck ownership and reload historical context on every transaction attempt.
            async Task<Board> CreateBoardWithActivityAsync(CancellationToken transactionCt)
            {
                var project = await _projectRepository.GetByIdForOwnedProjectAsync(projectId, ownerId, transactionCt);
                BoardAccessChecks.EnsureActiveOwnedProject(project);

                var nameExists = await _boardRepository.BoardNameExistsAsync(projectId, name, transactionCt);
                if (nameExists)
                    throw new ConflictException("Board name already exists.");

                EnsureBoardStartDateIsWithinLeeway(request.StartDate);

                if (board is null) {
                    board = new Board(projectId, name, description, request.StartDate, request.EndDate);
                }

                await _boardRepository.AddAsync(board, transactionCt);
                var snapshot = new ActivityEntitySnapshot(board.Id.ToString(), board.Name);
                _activityRecorder.Record(new RecordActivityRequest(
                    ActivityEventType.BoardCreated,
                    snapshot,
                    ownerId,
                    Project: new ActivityEntitySnapshot(project.Id.ToString(), project.Name),
                    Board: snapshot,
                    ActivityId: activityId));

                // Preserve repository conflict translation while saving history in the same transaction.
                await _boardRepository.SaveChangesAsync(transactionCt);
                return board;
            }

            // The exact activity proves a commit even if access or board state changes afterward.
            Task<bool> VerifyBoardOperationCommittedAsync(CancellationToken verificationCt)
                => _activityRecorder.IsRecordedAsync(activityId, verificationCt);

            var createdBoard = await _unitOfWork.ExecuteAsync(
                operation: CreateBoardWithActivityAsync,
                verifySucceeded: VerifyBoardOperationCommittedAsync,
                ct: ct);

            return new CreateBoardResponse(
                createdBoard.Id,
                createdBoard.ProjectId,
                createdBoard.Name,
                createdBoard.Description,
                createdBoard.StartDate,
                createdBoard.EndDate);
        }

        private static void EnsureBoardStartDateIsWithinLeeway(DateTime? startDate)
        {
            var oldestAllowedStartDate = DateTime.UtcNow.Date.AddMonths(-1);

            if (startDate.HasValue && startDate.Value.Date < oldestAllowedStartDate)
                throw new ArgumentException("StartDate cannot be more than one month before today.", nameof(CreateBoardRequest.StartDate));
        }
    }
}
