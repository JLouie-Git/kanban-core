namespace KanbanCore.Application.Features.Auth.Register
{
    public sealed record RegisterRequest(string Email, string Username, string Password)
    {
        public override string ToString() => $"{nameof(RegisterRequest)} {{ [REDACTED] }}";
    }
}
