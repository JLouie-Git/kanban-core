using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;
using Microsoft.Extensions.Caching.Memory;

namespace KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;

public sealed class GetProjectCreationHistoryHandler(
    ICurrentUser currentUser,
    IUserService userService,
    IProjectRepository projectRepository,
    TimeProvider clock,
    IMemoryCache cache)
{
    public async Task<ProjectCreationHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        await AdminAccessChecks.EnsureActiveAdminAsync(userService, currentUser.UserId, ct);

        var window = HistoryDateWindow.Create(rangeSelection, "Project creation", clock);
        
        return await AdminHistoryCache.GetOrCalculateAsync(cache, window, async () => {
            var counts = await projectRepository.CountProjectCreationsByPeriodAsync(
                window.StartUtc, window.CountEndUtc, window.Range, ct);
            return new ProjectCreationHistoryDto(window.Range, window.CalculatedAtUtc, window.FillMissingPeriods(counts));
        });
    }
}
