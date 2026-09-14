using KanbanCore.Infrastructure.Options;
using System.Net;
using FluentAssertions;
using KanbanCore.Api.Auth;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http;

namespace KanbanCore.Tests.Api
{
    public class RefreshTokenCookieTests
    {
        [Fact]
        public void Set_ShouldSendCookieOnlyToAuthRoutes_AndReplaceExistingToken()
        {
            var context = new DefaultHttpContext();
            var cookie = new RefreshTokenCookie(new HttpContextAccessor { HttpContext = context },
                Options.Create(new RefreshTokenOptions()));
            var cookies = new CookieContainer();
            var origin = new Uri("https://api.example.test");

            cookie.Set("refresh-token");
            cookies.SetCookies(origin, context.Response.Headers.SetCookie.ToString());
            context.Response.Headers.Clear();
            cookie.Set("replacement-token");
            cookies.SetCookies(origin, context.Response.Headers.SetCookie.ToString());

            foreach (var path in new[] { "/auth", "/auth/refresh", "/auth/logout" })
                cookies.GetCookieHeader(new Uri(origin, path))
                    .Should().Be("kanban_core_refresh_token=replacement-token");

            foreach (var path in new[] { "/", "/projects", "/me/change-password", "/authentication" })
                cookies.GetCookieHeader(new Uri(origin, path)).Should().BeEmpty();
        }

        [Theory]
        [InlineData("/auth/logout")]
        [InlineData("/me/change-password")]
        public void Clear_ShouldRemovePreviouslyIssuedCookie(string cleanupPath)
        {
            var context = new DefaultHttpContext();
            var cookie = new RefreshTokenCookie(new HttpContextAccessor { HttpContext = context },
                Options.Create(new RefreshTokenOptions()));
            var cookies = new CookieContainer();
            var origin = new Uri("https://api.example.test");
            cookie.Set("refresh-token");
            cookies.SetCookies(origin, context.Response.Headers.SetCookie.ToString());
            context.Response.Headers.Clear();
            context.Request.Path = cleanupPath;

            cookie.Clear();

            RefreshCookieAssertions.AssertOptions(context, string.Empty);
            cookies.SetCookies(new Uri(origin, cleanupPath), context.Response.Headers.SetCookie.ToString());
            cookies.GetCookieHeader(new Uri(origin, "/auth/refresh")).Should().BeEmpty();
        }
    }
}
