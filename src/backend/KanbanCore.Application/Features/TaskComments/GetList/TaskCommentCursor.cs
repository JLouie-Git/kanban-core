using System.Text.Json;

namespace KanbanCore.Application.Features.TaskComments.GetList;

public sealed record TaskCommentCursor(Guid TaskId, Guid? ParentCommentId, DateTime CreatedAt, Guid Id)
{
    public string Encode() => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));

    public static TaskCommentCursor? Decode(string? value, Guid taskId, Guid? parentCommentId)
    {
        if (value is null)
            return null;

        try {
            var cursor = JsonSerializer.Deserialize<TaskCommentCursor>(Convert.FromBase64String(value));
            if (cursor is null)
                throw new ArgumentException("Invalid comment cursor.", nameof(value));

            if (cursor.TaskId != taskId || cursor.ParentCommentId != parentCommentId)
                throw new ArgumentException("Invalid comment cursor.", nameof(value));

            if (cursor.Id == Guid.Empty || cursor.CreatedAt.Kind != DateTimeKind.Utc)
                throw new ArgumentException("Invalid comment cursor.", nameof(value));

            return cursor;
        } catch (Exception ex) when (ex is FormatException or JsonException) {
            throw new ArgumentException("Invalid comment cursor.", nameof(value), ex);
        }
    }
}
