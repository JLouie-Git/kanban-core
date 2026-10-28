namespace KanbanCore.Application.Common.Exceptions;

public sealed class StatusOrderAllocationException : Exception
{
    public StatusOrderAllocationException()
        : base("Status order allocation conflicted with another request.")
    {
    }
}
