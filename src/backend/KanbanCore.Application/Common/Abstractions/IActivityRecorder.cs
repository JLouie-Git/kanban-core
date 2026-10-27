using KanbanCore.Application.Features.Activities.Common;
using KanbanCore.Domain.Entities;

namespace KanbanCore.Application.Common.Abstractions;

public interface IActivityRecorder
{
    // Stages one record in the caller's unit of work; never saves or commits.
    // Call once per affected entity for bulk operations. Null actor means system.
    Activity Record(RecordActivityRequest request);
}
