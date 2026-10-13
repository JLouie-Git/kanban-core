namespace KanbanCore.Domain.Services
{
    public static class NameNormalizer
    {
        // Intentionally mirrors the PostgreSQL migration backfill:
        // btrim ASCII edge whitespace, then translate ASCII a-z to A-Z.
        public static string Normalize(string name)
        {
            var start = 0;
            var end = name.Length - 1;

            while (start <= end && IsAsciiWhitespace(name[start]))
                start++;

            while (end >= start && IsAsciiWhitespace(name[end]))
                end--;

            if (start > end)
                return string.Empty;

            return string.Create(end - start + 1, (name, start), static (buffer, state) =>
            {
                var (source, offset) = state;

                for (var i = 0; i < buffer.Length; i++)
                {
                    var value = source[offset + i];
                    buffer[i] = value is >= 'a' and <= 'z'
                        ? (char)(value - 'a' + 'A')
                        : value;
                }
            });
        }

        private static bool IsAsciiWhitespace(char value)
            => value is ' ' or '\t' or '\n' or '\r' or '\f' or '\v';
    }
}
