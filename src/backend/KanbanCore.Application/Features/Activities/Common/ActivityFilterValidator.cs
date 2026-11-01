namespace KanbanCore.Application.Features.Activities.Common;

public static class ActivityFilterValidator
{
    private static readonly TimeSpan FilterInterval = TimeSpan.FromMinutes(30);

    public static void Validate(ActivityFilterRequest? filters)
    {
        if (filters is null)
            return;

        if (filters.ActorUserId is not null && string.IsNullOrWhiteSpace(filters.ActorUserId))
            throw new ArgumentException("Actor user ID cannot be blank.", nameof(filters.ActorUserId));

        if (filters.SystemOnly && filters.ActorUserId is not null)
            throw new ArgumentException("SystemOnly cannot be combined with ActorUserId.", nameof(filters.SystemOnly));

        if (filters.EventType.HasValue && !Enum.IsDefined(filters.EventType.Value))
            throw new ArgumentException("Event type must be a defined activity event.", nameof(filters.EventType));

        if (filters.StartAt.HasValue && filters.StartAt.Value.Offset != TimeSpan.Zero)
            throw new ArgumentException("StartAt must use UTC (Z or +00:00).", nameof(filters.StartAt));

        if (filters.EndAt.HasValue && filters.EndAt.Value.Offset != TimeSpan.Zero)
            throw new ArgumentException("EndAt must use UTC (Z or +00:00).", nameof(filters.EndAt));

        if (filters.StartAt.HasValue && filters.StartAt.Value.Ticks % FilterInterval.Ticks != 0)
            throw new ArgumentException("StartAt must use a 30-minute interval (HH:00 or HH:30, with zero seconds and fractions).", nameof(filters.StartAt));

        if (filters.EndAt.HasValue && filters.EndAt.Value.Ticks % FilterInterval.Ticks != 0)
            throw new ArgumentException("EndAt must use a 30-minute interval (HH:00 or HH:30, with zero seconds and fractions).", nameof(filters.EndAt));

        if (filters.StartAt.HasValue && filters.EndAt.HasValue && filters.StartAt >= filters.EndAt)
            throw new ArgumentException("StartAt must be earlier than EndAt.", nameof(filters.EndAt));
    }
}
