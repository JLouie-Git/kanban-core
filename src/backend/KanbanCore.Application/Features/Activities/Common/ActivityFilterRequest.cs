using System.ComponentModel.DataAnnotations;
using KanbanCore.Domain.Enums;

namespace KanbanCore.Application.Features.Activities.Common;

public sealed record ActivityFilterRequest
{
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? ActorUserId { get; init; }
    public ActivityEventType? EventType { get; init; }
    public DateTimeOffset? StartAt { get; init; }
    public DateTimeOffset? EndAt { get; init; }
    public bool SystemOnly { get; init; }
}
