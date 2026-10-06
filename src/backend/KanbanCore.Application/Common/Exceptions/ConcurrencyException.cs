namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class ConcurrencyException : ExpectedApplicationException
    {
        public ConcurrencyException(string message) : base(message) { }
    }
}
