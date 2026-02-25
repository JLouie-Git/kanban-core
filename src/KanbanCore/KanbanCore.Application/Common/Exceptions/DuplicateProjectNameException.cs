namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class DuplicateProjectNameException : Exception
    {
        public DuplicateProjectNameException(string message) : base(message) { }
    }
}
