namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class IdentityConflictException : Exception
    {
        public IdentityConflictException(string message) : base(message) { }

        public static IdentityConflictException FromErrors(IEnumerable<string> errors)
            => new(string.Join(", ", errors));
    }
}
