namespace KanbanCore.Application.Common.Exceptions
{
    public sealed class InvalidCredentialsException : ExpectedApplicationException
    {
        public InvalidCredentialsException(string message)
            : base(message)
        {
        }
    }
}
