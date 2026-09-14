using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace KanbanCore.Tests.Api
{
    internal static class RefreshCookieAssertions
    {
        public static void AssertOptions(
            HttpContext context, string expectedValue = "refresh-token", string expectedPath = "/auth")
        {
            var cookies = context.Response.Headers.SetCookie
                .Select(header => SetCookieHeaderValue.Parse(header!)).ToArray();
            cookies.Should().HaveCount(2);
            var legacyCookie = cookies.Should().ContainSingle(c => c.Path == "/").Subject;
            legacyCookie.Name.ToString().Should().Be("kanban_core_refresh_token");
            legacyCookie.Value.ToString().Should().BeEmpty();
            legacyCookie.Expires.Should().Be(DateTimeOffset.UnixEpoch);
            legacyCookie.HttpOnly.Should().BeTrue();
            legacyCookie.Secure.Should().BeTrue();
            legacyCookie.SameSite.Should().Be(Microsoft.Net.Http.Headers.SameSiteMode.None);
            var cookie = cookies.Should().ContainSingle(c => c.Path == expectedPath).Subject;
            cookie.Name.ToString().Should().Be("kanban_core_refresh_token");
            cookie.Value.ToString().Should().Be(expectedValue);
            cookie.Path.ToString().Should().Be(expectedPath);
            cookie.HttpOnly.Should().BeTrue();
            cookie.Secure.Should().BeTrue();
            cookie.SameSite.Should().Be(Microsoft.Net.Http.Headers.SameSiteMode.None);
            if (expectedValue.Length == 0)
                cookie.Expires.Should().Be(DateTimeOffset.UnixEpoch);
            else
                cookie.Expires.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(14), TimeSpan.FromSeconds(30));
        }
    }
}
