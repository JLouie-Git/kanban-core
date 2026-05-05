namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class ColumnOrderAllocationException : Exception
    {
        public ColumnOrderAllocationException()
            : base("Column order allocation conflicted with another request.")
        {
        }
    }
}
