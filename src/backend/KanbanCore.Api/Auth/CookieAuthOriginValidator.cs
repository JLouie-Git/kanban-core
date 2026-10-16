using Microsoft.Extensions.Primitives;

namespace KanbanCore.Api.Auth
{
    public sealed class CookieAuthOriginValidator
    {
        private readonly IConfiguration _configuration;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public CookieAuthOriginValidator(IConfiguration configuration, IHttpContextAccessor http)
        {
            _configuration = configuration;
            _httpContextAccessor = http;
        }

        public bool IsAllowed()
        {
            return IsAllowed(allowMissingOriginWhenNoRefreshCookie: true);
        }

        public bool IsAllowedForCookieIssue()
        {
            return IsAllowed(allowMissingOriginWhenNoRefreshCookie: false);
        }

        private bool IsAllowed(bool allowMissingOriginWhenNoRefreshCookie)
        {
            var request = HttpContext.Request;
            var origin = request.Headers.Origin;

            if (!StringValues.IsNullOrEmpty(origin))
                return IsAllowedOrigin(origin.ToString());

            var referer = request.Headers.Referer;
            if (!StringValues.IsNullOrEmpty(referer) &&
                Uri.TryCreate(referer.ToString(), UriKind.Absolute, out var refererUri))
                return IsAllowedOrigin(GetOrigin(refererUri));

            return allowMissingOriginWhenNoRefreshCookie &&
                !request.Cookies.ContainsKey(RefreshTokenCookie.Name);
        }

        private bool IsAllowedOrigin(string origin)
        {
            var request = HttpContext.Request;
            var allowedOrigins = _configuration
                .GetSection("Cors:AllowedOrigins")
                .Get<string[]>() ?? [];
            var sameOrigin = $"{request.Scheme}://{request.Host}";

            return string.Equals(origin, sameOrigin, StringComparison.OrdinalIgnoreCase) ||
                allowedOrigins.Any(allowed =>
                    string.Equals(
                        allowed.TrimEnd('/'),
                        origin.TrimEnd('/'),
                        StringComparison.OrdinalIgnoreCase));
        }

        private static string GetOrigin(Uri uri)
        {
            return uri.IsDefaultPort
                ? $"{uri.Scheme}://{uri.Host}"
                : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
        }

        private HttpContext HttpContext =>
            _httpContextAccessor.HttpContext ?? throw new InvalidOperationException("No HttpContext");
    }
}
