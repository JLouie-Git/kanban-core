namespace KanbanCore.Application.Features.Admin.Projects.Lookup
{
    public sealed record GetProjectLookupRequest(
        string? Search = null,
        int Page = 1,
        int PageSize = 20
    );
}
