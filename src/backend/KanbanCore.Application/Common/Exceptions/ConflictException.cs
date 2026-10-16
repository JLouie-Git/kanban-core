namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class ConflictException : ExpectedApplicationException
    {
        public ConflictException(string message) : base(message) { }
    }
}
