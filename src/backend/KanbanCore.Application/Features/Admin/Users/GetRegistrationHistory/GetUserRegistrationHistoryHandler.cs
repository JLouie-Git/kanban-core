using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Persistence;
using Microsoft.Extensions.Caching.Memory;

namespace KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;

public sealed class GetUserRegistrationHistoryHandler(
    ICurrentUser currentUser,
    IUserService userService,
    IUserRegistrationHistoryRepository repository,
    TimeProvider clock,
    IMemoryCache cache)
{
    public async Task<UserRegistrationHistoryDto> HandleAsync(string? rangeSelection, CancellationToken ct)
    {
        await AdminAccessChecks.EnsureActiveAdminAsync(userService, currentUser.UserId, ct);

        var window = HistoryDateWindow.Create(rangeSelection, "Registration", clock);
        
        return await AdminHistoryCache.GetOrCalculateAsync(cache, window, async () => {
            var counts = await repository.CountByPeriodAsync(window.StartUtc, window.CountEndUtc, window.Range, ct);
            return new UserRegistrationHistoryDto(window.Range, window.CalculatedAtUtc, window.FillMissingPeriods(counts));
        });
    }
}
