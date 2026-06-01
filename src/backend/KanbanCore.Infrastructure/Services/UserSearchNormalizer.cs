namespace KanbanCore.Infrastructure.Services
{
    internal static class UserSearchNormalizer
    {
        public static string Normalize(string value)
            => value.Trim().ToUpperInvariant();
    }
}
