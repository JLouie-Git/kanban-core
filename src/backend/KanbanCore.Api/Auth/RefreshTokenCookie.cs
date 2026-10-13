using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Api.Auth
{
    public sealed class RefreshTokenCookie
    {
        public const string Name = "kanban_core_refresh_token";

        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly RefreshTokenOptions _options;

        public RefreshTokenCookie(IHttpContextAccessor http, IOptions<RefreshTokenOptions> options)
        {
            _httpContextAccessor = http;
            _options = options.Value;
        }

        public string? Read()
        {
            return HttpContext.Request.Cookies[Name];
        }

        public void Set(string refreshToken)
        {
            ClearLegacyCookie();
            var options = CreateOptions();
            options.Expires = DateTimeOffset.UtcNow.AddDays(_options.LifetimeDays);
            HttpContext.Response.Cookies.Append(Name, refreshToken, options);
        }

        public void Clear()
        {
            ClearLegacyCookie();
            HttpContext.Response.Cookies.Delete(Name, CreateOptions());
        }

        private void ClearLegacyCookie()
        {
            // Expire cookies issued before the API routes used a common prefix.
            var options = CreateOptions();
            options.Path = "/";
            HttpContext.Response.Cookies.Delete(Name, options);
            options.Path = HttpContext.Request.PathBase.Add("/auth").ToUriComponent();
            HttpContext.Response.Cookies.Delete(Name, options);
        }

        private CookieOptions CreateOptions()
        {
            return new CookieOptions
            {
                Path = HttpContext.Request.PathBase.Add("/api/auth").ToUriComponent(),
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None
            };
        }

        private HttpContext HttpContext =>
            _httpContextAccessor.HttpContext ?? throw new InvalidOperationException("No HttpContext");
    }
}
