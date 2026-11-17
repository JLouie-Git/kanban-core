using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Persistence;

namespace KanbanCore.Application.Features.Me.GetDashboardTaskCompletionHistory;

public sealed class GetDashboardTaskCompletionHistoryHandler
{
    private readonly ICurrentUser _currentUser;
    private readonly ITaskRepository _taskRepository;
    private readonly TimeProvider _clock;

    public GetDashboardTaskCompletionHistoryHandler(
        ICurrentUser currentUser, ITaskRepository taskRepository, TimeProvider clock)
    {
        _currentUser = currentUser;
        _taskRepository = taskRepository;
        _clock = clock;
    }

    public async Task<DashboardTaskCompletionHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        var window = HistoryDateWindow.Create(rangeSelection, "Task completion", _clock);
        var counts = await _taskRepository.CountAssignedTaskCompletionsByPeriodAsync(
            _currentUser.UserId, window.StartUtc, window.CountEndUtc, window.Range, ct);

        return new DashboardTaskCompletionHistoryDto(window.Range, window.FillMissingPeriods(counts));
    }
}
