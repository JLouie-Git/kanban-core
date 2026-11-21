using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.Constants;
using KanbanCore.Application.Common.Exceptions;
using KanbanCore.Application.Persistence;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Me.GetDashboardTasks
{
    public sealed class GetDashboardTasksHandler
    {
        private const int PreviewLimit = 10;

        private readonly ICurrentUser _currentUser;
        private readonly ITaskRepository _taskRepository;

        public GetDashboardTasksHandler(ICurrentUser currentUser, ITaskRepository taskRepository)
        {
            _currentUser = currentUser;
            _taskRepository = taskRepository;
        }

        public Task<IReadOnlyList<DashboardTaskDto>> HandleAsync(GetDashboardTasksRequest request, CancellationToken ct)
        {
            StatusOutcome? outcome = request.Outcome?.ToLowerInvariant() switch
            {
                null or TaskOutcomeFilterConstants.Unfinished => StatusOutcome.None,
                TaskOutcomeFilterConstants.Completed => StatusOutcome.Completed,
                TaskOutcomeFilterConstants.Cancelled => StatusOutcome.Cancelled,
                TaskOutcomeFilterConstants.Rejected => StatusOutcome.Rejected,
                TaskOutcomeFilterConstants.All => null,
                _ => throw new InvalidInputException("Outcome must be Unfinished, Completed, Cancelled, Rejected, or All.")
            };

            return _taskRepository.GetAssignedTaskPreviewAsync(_currentUser.UserId, outcome, PreviewLimit, ct);
        }
    }
}
