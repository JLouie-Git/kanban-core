using System.Text.Json;

namespace KanbanCore.Application.Features.Activities.Common;

public sealed record ActivityCursor(
    string Scope, Guid? ParentId, Guid ResourceId, ActivityFilterRequest Filters,
    DateTime OccurredAt, Guid Id, int Version = 1, string? AccountUserId = null)
{
    public const string ProjectScope = "project";
    public const string BoardScope = "board";
    public const string TaskScope = "task";
    public const string AccountScope = "account";

    private const int MaximumEncodedLength = 8192;

    public string Encode() => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));

    public static ActivityCursor? Decode(
        string? value, string scope, Guid? parentId, Guid resourceId, ActivityFilterRequest? filters,
        string? accountUserId = null)
    {
        if (value is null)
            return null;

        if (value.Length > MaximumEncodedLength)
            throw new ArgumentException("Invalid activity cursor.", nameof(value));

        try {
            var cursor = JsonSerializer.Deserialize<ActivityCursor>(Convert.FromBase64String(value));
            if (cursor is null || 
                cursor.Version != 1 || 
                cursor.Scope != scope ||
                cursor.ParentId != parentId || 
                cursor.ResourceId != resourceId ||
                cursor.AccountUserId != accountUserId ||
                cursor.Filters != (filters ?? new ActivityFilterRequest()) ||
                cursor.Id == Guid.Empty ||
                cursor.OccurredAt.Ticks == 0 || 
                cursor.OccurredAt.Kind != DateTimeKind.Utc)
                throw new ArgumentException("Invalid activity cursor.", nameof(value));

            return cursor;
        } catch (Exception ex) when (ex is FormatException or JsonException) {
            throw new ArgumentException("Invalid activity cursor.", nameof(value), ex);
        }
    }
}
