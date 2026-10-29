using System.Globalization;
using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;
using KanbanCore.Domain.Enums;
using KanbanCore.Domain.ValueObjects;

namespace KanbanCore.Application.Features.Projects.Common;

internal static class ProjectActivity
{
    public static RecordActivityRequest Create(
        Project project,
        ActivityEventType eventType,
        string actorUserId,
        Guid activityId,
        IReadOnlyCollection<ActivityFieldChangeRequest>? changes = null)
    {
        var snapshot = new ActivityEntitySnapshot(project.Id.ToString(), project.Name);
        return new(eventType, snapshot, actorUserId,
            Project: snapshot, FieldChanges: changes, ActivityId: activityId);
    }

    public static DateTime? NormalizeDate(DateTime? value)
    {
        if (!value.HasValue)
            return null;

        // PostgreSQL stores microseconds; compare and record the value that will persist.
        var ticks = value.Value.Ticks - value.Value.Ticks % TimeSpan.TicksPerMicrosecond;
        return new DateTime(ticks, value.Value.Kind);
    }

    public static string? FormatDate(DateTime? value) => value?.ToString("O", CultureInfo.InvariantCulture);
}
