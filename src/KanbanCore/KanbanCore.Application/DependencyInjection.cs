using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetMine;
using Microsoft.Extensions.DependencyInjection;

namespace KanbanCore.Application
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddApplication(this IServiceCollection services)
        {
            services.AddScoped<CreateProjectHandler>();
            services.AddScoped<GetMyProjectHandler>();

            return services;
        }
    }
}
