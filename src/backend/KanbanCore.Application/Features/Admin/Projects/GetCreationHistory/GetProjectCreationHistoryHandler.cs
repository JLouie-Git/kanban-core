using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;
using Microsoft.Extensions.Caching.Memory;

namespace KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;

public sealed class GetProjectCreationHistoryHandler
{
    private readonly ICurrentUser _currentUser;
    private readonly IUserService _userService;
    private readonly IProjectRepository _projectRepository;
    private readonly TimeProvider _clock;
    private readonly IMemoryCache _cache;

    public GetProjectCreationHistoryHandler(
        ICurrentUser currentUser,
        IUserService userService,
        IProjectRepository projectRepository,
        TimeProvider clock,
        IMemoryCache cache)
    {
        _currentUser = currentUser;
        _userService = userService;
        _projectRepository = projectRepository;
        _clock = clock;
        _cache = cache;
    }

    public async Task<ProjectCreationHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        await AdminAccessChecks.EnsureActiveAdminAsync(_userService, _currentUser.UserId, ct);

        var window = HistoryDateWindow.Create(rangeSelection, "Project creation", _clock);

        return await AdminHistoryCache.GetOrCalculateAsync(_cache, window, async () => {
            var counts = await _projectRepository.CountProjectCreationsByPeriodAsync(
                window.StartUtc, window.CountEndUtc, window.Range, ct);
            return new ProjectCreationHistoryDto(window.Range, window.CalculatedAtUtc, window.FillMissingPeriods(counts));
        });
    }
}
