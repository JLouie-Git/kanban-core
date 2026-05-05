namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class IdentityOperationException : Exception
    {
        public IdentityOperationException(string message) : base(message) { }

        public static IdentityOperationException FromErrors(IEnumerable<string> errors)
            => new(string.Join(", ", errors));
    }
}
