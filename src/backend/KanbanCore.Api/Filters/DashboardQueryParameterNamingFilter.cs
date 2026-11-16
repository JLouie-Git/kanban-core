using System.Text.Json;
using KanbanCore.Application.Features.Admin.Common;
using KanbanCore.Application.Features.Me.GetDashboardTasks;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace KanbanCore.Api.Filters;

internal sealed class DashboardQueryParameterNamingFilter : IParameterFilter
{
    public void Apply(IOpenApiParameter parameter, ParameterFilterContext context)
    {
        if (parameter is not OpenApiParameter queryParameter ||
            queryParameter.In != ParameterLocation.Query ||
            queryParameter.Name is null) {
            return;
        }

        var requestType = context.ApiParameterDescription.ModelMetadata?.ContainerType;
        var isDashboardRequest = 
            requestType == typeof(AdminHistoryRangeRequest) ||
            requestType == typeof(GetDashboardTasksRequest);

        if (isDashboardRequest)
            queryParameter.Name = JsonNamingPolicy.CamelCase.ConvertName(queryParameter.Name);
    }
}
