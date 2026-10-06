namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class ForbiddenException : ExpectedApplicationException
    {
        public ForbiddenException(string message) : base(message) { }
    }
}
