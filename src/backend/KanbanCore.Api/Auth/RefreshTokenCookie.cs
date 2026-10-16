namespace KanbanCore.Api.Auth
{
    public sealed class RefreshTokenCookie
    {
        public const string Name = "kanban_core_refresh_token";

        private readonly IHttpContextAccessor _http;

        public RefreshTokenCookie(IHttpContextAccessor http)
        {
            _http = http;
        }

        public string? Read()
        {
            return HttpContext.Request.Cookies[Name];
        }

        public void Set(string refreshToken)
        {
            HttpContext.Response.Cookies.Append(Name, refreshToken, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None,
                Expires = DateTimeOffset.UtcNow.AddDays(14)
            });
        }

        public void Clear()
        {
            HttpContext.Response.Cookies.Delete(Name, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None
            });
        }

        private HttpContext HttpContext =>
            _http.HttpContext ?? throw new InvalidOperationException("No HttpContext");
    }
}
