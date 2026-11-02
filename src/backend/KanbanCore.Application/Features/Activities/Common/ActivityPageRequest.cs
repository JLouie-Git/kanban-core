using System.ComponentModel.DataAnnotations;

namespace KanbanCore.Application.Features.Activities.Common;

public sealed record ActivityPageRequest(int PageSize = 20)
{
    public const int MaximumPageSize = 100;

    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Cursor { get; init; }

    public void Validate()
    {
        if (PageSize < 1 || PageSize > MaximumPageSize)
            throw new ArgumentOutOfRangeException(nameof(PageSize), $"PageSize must be between 1 and {MaximumPageSize}.");
    }
}
