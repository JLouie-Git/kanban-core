namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class InvalidInputException : ExpectedApplicationException
    {
        public InvalidInputException(string message) : base(message) { }
    }
}
