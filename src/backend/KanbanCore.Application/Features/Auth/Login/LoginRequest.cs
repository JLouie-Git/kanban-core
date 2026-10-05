namespace KanbanCore.Application.Features.Auth.Login
{
    public sealed record LoginRequest(string Identifier, string Password)
    {
        public override string ToString() => $"{nameof(LoginRequest)} {{ [REDACTED] }}";
    }
}
