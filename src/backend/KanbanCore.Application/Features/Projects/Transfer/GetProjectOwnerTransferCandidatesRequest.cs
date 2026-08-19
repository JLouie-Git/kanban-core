namespace KanbanCore.Application.Features.Projects.Transfer
{
    public sealed record GetProjectOwnerTransferCandidatesRequest(
        string? Search = null,
        int Page = 1,
        int PageSize = 20
    );
}
