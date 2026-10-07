using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Api.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace KanbanCore.Api.Startup;

public static class RealtimeExtensions
{
    public static IServiceCollection AddKanbanRealtime(this IServiceCollection services)
    {
        services.AddSignalR(options => options.AddFilter<KanbanHubFilter>());
        services.AddSingleton<BoardSubscriptions>();
        services.AddScoped<IBoardChangeNotifier, SignalRBoardChangeNotifier>();
        return services;
    }
}
