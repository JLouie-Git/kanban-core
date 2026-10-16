namespace KanbanCore.Application.Features.Me.ChangePassword
{
    public sealed record ChangeMyPasswordRequest(string CurrentPassword, string NewPassword)
    {
        public override string ToString() => $"{nameof(ChangeMyPasswordRequest)} {{ [REDACTED] }}";
    }
}
