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
        [InlineData(false)]
        [InlineData(true)]
        public void Set_ShouldSendCookieOnlyToAuthRoutes_AndReplaceExistingToken(bool hasLegacyCookie)
        {
            var context = new DefaultHttpContext();
            var cookie = new RefreshTokenCookie(new HttpContextAccessor { HttpContext = context },
                Options.Create(new RefreshTokenOptions()));
            var cookies = new CookieContainer();
            var origin = new Uri("https://api.example.test");
            if (hasLegacyCookie)
                cookies.SetCookies(origin, "kanban_core_refresh_token=legacy-token; path=/; secure; httponly");

            cookie.Set("refresh-token");
            ApplyCookies(cookies, origin, context);
            cookies.GetCookieHeader(new Uri(origin, "/projects")).Should().BeEmpty();
            context.Response.Headers.Clear();
            cookie.Set("replacement-token");
            ApplyCookies(cookies, origin, context);

            foreach (var path in new[] { "/auth", "/auth/refresh", "/auth/logout" })
                cookies.GetCookieHeader(new Uri(origin, path))
                    .Should().Be("kanban_core_refresh_token=replacement-token");

            foreach (var path in new[] { "/", "/projects", "/me/change-password", "/authentication" })
                cookies.GetCookieHeader(new Uri(origin, path)).Should().BeEmpty();
        }

        [Theory]
        [InlineData("/auth/logout", false, true)]
        [InlineData("/auth/logout", true, false)]
        [InlineData("/auth/logout", true, true)]
        [InlineData("/me/change-password", false, true)]
        [InlineData("/me/change-password", true, false)]
        [InlineData("/me/change-password", true, true)]
        public void Clear_ShouldRemovePreviouslyIssuedCookie(
            string cleanupPath, bool hasLegacyCookie, bool hasScopedCookie)
        {
            var context = new DefaultHttpContext();
            var cookie = new RefreshTokenCookie(new HttpContextAccessor { HttpContext = context },
                Options.Create(new RefreshTokenOptions()));
            var cookies = new CookieContainer();
            var origin = new Uri("https://api.example.test");
            if (hasLegacyCookie)
                cookies.SetCookies(origin, "kanban_core_refresh_token=legacy-token; path=/; secure; httponly");
            if (hasScopedCookie)
                cookies.SetCookies(origin, "kanban_core_refresh_token=refresh-token; path=/auth; secure; httponly");
            context.Request.Path = cleanupPath;

            cookie.Clear();

            RefreshCookieAssertions.AssertOptions(context, string.Empty);
            ApplyCookies(cookies, new Uri(origin, cleanupPath), context);
            cookies.GetCookieHeader(new Uri(origin, "/auth/refresh")).Should().BeEmpty();
            cookies.GetCookieHeader(new Uri(origin, "/projects")).Should().BeEmpty();
        }

        private static void ApplyCookies(CookieContainer cookies, Uri responseUri, HttpContext context)
        {
            foreach (var header in context.Response.Headers.SetCookie)
                cookies.SetCookies(responseUri, header!);
        }
    }
}
