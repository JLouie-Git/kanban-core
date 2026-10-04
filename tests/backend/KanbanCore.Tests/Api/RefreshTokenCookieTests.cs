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
        [Theory]
        [InlineData(false, "")]
        [InlineData(true, "")]
        [InlineData(true, "/kanban")]
        [InlineData(true, "/teams/kanban")]
        [InlineData(true, "/kanban/")]
        public void Set_ShouldSendCookieOnlyToAuthRoutes_AndReplaceExistingToken(bool hasLegacyCookie, string pathBase)
        {
            var context = new DefaultHttpContext();
            context.Request.PathBase = pathBase;
            var prefix = pathBase.TrimEnd('/');
            var cookie = new RefreshTokenCookie(new HttpContextAccessor { HttpContext = context },
                Options.Create(new RefreshTokenOptions()));
            var cookies = new CookieContainer();
            var origin = new Uri("https://api.example.test");
            if (hasLegacyCookie)
            {
                cookies.SetCookies(origin, "kanban_core_refresh_token=legacy-token; path=/; secure; httponly");
                cookies.SetCookies(origin, $"kanban_core_refresh_token=old-scoped-token; path={prefix}/auth; secure; httponly");
            }

            cookie.Set("refresh-token");
            RefreshCookieAssertions.AssertOptions(context, expectedPath: prefix + "/api/auth");
            ApplyCookies(cookies, origin, context);
            cookies.GetCookieHeader(new Uri(origin, "/projects")).Should().BeEmpty();
            context.Response.Headers.Clear();
            cookie.Set("replacement-token");
            ApplyCookies(cookies, origin, context);

            foreach (var path in new[] { "/api/auth", "/api/auth/refresh", "/api/auth/logout" })
                cookies.GetCookieHeader(new Uri(origin, prefix + path))
                    .Should().Be("kanban_core_refresh_token=replacement-token");

            foreach (var path in new[] { "/", "/api/projects", "/api/me/change-password", "/auth/refresh", "/authentication" })
                cookies.GetCookieHeader(new Uri(origin, prefix + path)).Should().BeEmpty();
            if (prefix.Length > 0)
                cookies.GetCookieHeader(new Uri(origin, "/api/auth/refresh")).Should().BeEmpty();
        }

        [Theory]
        [InlineData("/api/auth/logout", false, true)]
        [InlineData("/api/auth/logout", true, false)]
        [InlineData("/api/auth/logout", true, true)]
        [InlineData("/api/me/change-password", false, true)]
        [InlineData("/api/me/change-password", true, false)]
        [InlineData("/api/me/change-password", true, true)]
        [InlineData("/api/auth/logout", true, true, "/kanban")]
        [InlineData("/api/me/change-password", true, true, "/kanban")]
        public void Clear_ShouldRemovePreviouslyIssuedCookie(
            string cleanupPath, bool hasLegacyCookie, bool hasScopedCookie, string pathBase = "")
        {
            var context = new DefaultHttpContext();
            context.Request.PathBase = pathBase;
            var cookie = new RefreshTokenCookie(new HttpContextAccessor { HttpContext = context },
                Options.Create(new RefreshTokenOptions()));
            var cookies = new CookieContainer();
            var origin = new Uri("https://api.example.test");
            if (hasLegacyCookie)
            {
                cookies.SetCookies(origin, "kanban_core_refresh_token=legacy-token; path=/; secure; httponly");
                cookies.SetCookies(origin, $"kanban_core_refresh_token=old-scoped-token; path={pathBase}/auth; secure; httponly");
            }
            if (hasScopedCookie)
                cookies.SetCookies(origin, $"kanban_core_refresh_token=refresh-token; path={pathBase}/api/auth; secure; httponly");
            context.Request.Path = cleanupPath;

            cookie.Clear();

            RefreshCookieAssertions.AssertOptions(context, string.Empty, pathBase + "/api/auth");
            ApplyCookies(cookies, new Uri(origin, pathBase + cleanupPath), context);
            cookies.GetCookieHeader(new Uri(origin, pathBase + "/api/auth/refresh")).Should().BeEmpty();
            cookies.GetCookieHeader(new Uri(origin, pathBase + "/auth/refresh")).Should().BeEmpty();
            cookies.GetCookieHeader(new Uri(origin, "/projects")).Should().BeEmpty();
        }

        private static void ApplyCookies(CookieContainer cookies, Uri responseUri, HttpContext context)
        {
            foreach (var header in context.Response.Headers.SetCookie)
                cookies.SetCookies(responseUri, header!);
        }
    }
}
