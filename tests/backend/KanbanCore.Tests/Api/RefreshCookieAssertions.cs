using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace KanbanCore.Tests.Api
{
    internal static class RefreshCookieAssertions
    {
        public static void AssertOptions(HttpContext context, string expectedValue = "refresh-token")
        {
            var header = context.Response.Headers.SetCookie.Should().ContainSingle().Subject;
            var cookie = SetCookieHeaderValue.Parse(header!);
            cookie.Name.ToString().Should().Be("kanban_core_refresh_token");
            cookie.Value.ToString().Should().Be(expectedValue);
            cookie.Path.ToString().Should().Be("/auth");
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
