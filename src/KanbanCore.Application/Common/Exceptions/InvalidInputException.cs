namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class InvalidInputException : Exception
    {
        public InvalidInputException(string message) : base(message) { }
    }
}
