namespace KanbanCore.Application.Features.Admin.Users.Lookup
{
    public sealed record GetUserLookupRequest(
        string? Search = null,
        int Page = 1,
        int PageSize = 20
    );
}
