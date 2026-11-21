using KanbanCore.Application.Common.History;
using Microsoft.Extensions.Caching.Memory;

namespace KanbanCore.Application.Features.Admin.Common;

internal static class AdminHistoryCache
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    public static async Task<T> GetOrCalculateAsync<T>(
        IMemoryCache cache, HistoryDateWindow window, Func<Task<T>> calculate)
        where T : class
    {
        var key = (typeof(T), window.Range, window.StartUtc, window.CountEndUtc);
        if (cache.TryGetValue<T>(key, out var cached) && cached is not null)
            return cached;

        var result = await calculate();
        cache.Set(key, result, Lifetime);
        return result;
    }
}
