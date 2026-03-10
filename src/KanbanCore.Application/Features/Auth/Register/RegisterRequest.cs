namespace KanbanCore.Application.Features.Auth.Register
{
    public sealed record RegisterRequest(string Email, string Username, string Password);
}
