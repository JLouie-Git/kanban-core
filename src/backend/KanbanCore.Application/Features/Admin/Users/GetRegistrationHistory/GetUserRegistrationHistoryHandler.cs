using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;
using Microsoft.Extensions.Caching.Memory;

namespace KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;

public sealed class GetUserRegistrationHistoryHandler
{
    private readonly ICurrentUser _currentUser;
    private readonly IUserService _userService;
    private readonly IUserRegistrationHistoryRepository _repository;
    private readonly TimeProvider _clock;
    private readonly IMemoryCache _cache;

    public GetUserRegistrationHistoryHandler(
        ICurrentUser currentUser,
        IUserService userService,
        IUserRegistrationHistoryRepository repository,
        TimeProvider clock,
        IMemoryCache cache)
    {
        _currentUser = currentUser;
        _userService = userService;
        _repository = repository;
        _clock = clock;
        _cache = cache;
    }

    public async Task<UserRegistrationHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        await AdminAccessChecks.EnsureActiveAdminAsync(_userService, _currentUser.UserId, ct);

        var window = HistoryDateWindow.Create(rangeSelection, "Registration", _clock);

        return await AdminHistoryCache.GetOrCalculateAsync(_cache, window, async () => {
            var counts = await _repository.CountByPeriodAsync(window.StartUtc, window.CountEndUtc, window.Range, ct);
            return new UserRegistrationHistoryDto(window.Range, window.CalculatedAtUtc, window.FillMissingPeriods(counts));
        });
    }
}
