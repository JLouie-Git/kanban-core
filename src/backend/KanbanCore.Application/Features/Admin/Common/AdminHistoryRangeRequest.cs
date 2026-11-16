using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Admin.Common;

public sealed record AdminHistoryRangeRequest
{
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Range { get; init; }
}
