namespace KanbanCore.Application.Features.Admin.Users.Lookup
{
    public sealed record UserLookupDto(
        string Id,
        string? DisplayName,
        string? Email
    );
}
