using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Me.GetDashboardTasks
{
    public sealed record GetDashboardTasksRequest
    {
        [DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? Outcome { get; init; }
    }
}
