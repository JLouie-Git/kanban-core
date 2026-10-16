using FluentAssertions;
using KanbanCore.Domain.Services;

namespace KanbanCore.Tests.Domain
{
    public class NameNormalizerTests
    {
        [Theory]
        [InlineData("  sprint board  ", "SPRINT BOARD")]
        [InlineData("\tproject name\r\n", "PROJECT NAME")]
        [InlineData("mañana", "MAñANA")]
        [InlineData("\u00A0name\u00A0", "\u00A0NAME\u00A0")]
        public void Normalize_ShouldMatchMigrationBackfillRule(string name, string expected)
        {
            var result = NameNormalizer.Normalize(name);

            result.Should().Be(expected);
        }
    }
}
