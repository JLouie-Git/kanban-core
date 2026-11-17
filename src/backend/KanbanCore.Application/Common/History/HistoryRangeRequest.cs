using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Common.History;

public sealed record HistoryRangeRequest
{
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Range { get; init; }
}
