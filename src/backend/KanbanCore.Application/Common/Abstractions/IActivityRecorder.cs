using KanbanCore.Application.Features.Activities.Common;

namespace KanbanCore.Application.Common.Abstractions;

public interface IActivityRecorder
{
    // Stages one record in the caller's unit of work; never saves or commits.
    // Call once per affected entity for bulk operations. Null actor means system.
    void Record(RecordActivityRequest request);

    Task<bool> IsRecordedAsync(Guid activityId, CancellationToken ct);
}
