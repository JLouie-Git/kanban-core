namespace KanbanCore.Application.Common.Exceptions;

/// <summary>
/// An expected business rejection that the API can return without error diagnostics.
/// Internal operation failures must not derive from this type.
/// </summary>
public abstract class ExpectedApplicationException : Exception
{
    protected ExpectedApplicationException(string message) : base(message) { }
}
