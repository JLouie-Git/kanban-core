namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class NotFoundException : ExpectedApplicationException
    {
        public NotFoundException(string message) : base(message) { }
    }
}
