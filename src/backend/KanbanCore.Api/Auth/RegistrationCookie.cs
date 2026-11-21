using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Api.Auth;

public sealed class RegistrationCookie
{
    private readonly IHttpContextAccessor _http;
    private readonly IOptions<RegistrationOptions> _options;
    private readonly TimeProvider _clock;

    public RegistrationCookie(
        IHttpContextAccessor http,
        IOptions<RegistrationOptions> options,
        TimeProvider clock)
    {
        _http = http;
        _options = options;
        _clock = clock;
    }

    public static string Name(Guid id) => "__Secure-kanbancore-registration-" + id.ToString("N");
    public string Read(Guid id) => _http.HttpContext!.Request.Cookies[Name(id)] ?? string.Empty;

    public void Set(RegistrationStartResult result)
    {
        // Cover every resend grace period and the completion window; server-side deadlines remain authoritative.
        var windows = (_options.Value.MaxOtpResends + 1) * (_options.Value.MaxOtpResends + 2) / 2;
        var lifetime = _options.Value.OtpLifetimeMinutes * windows + _options.Value.SessionLifetimeMinutes;
        _http.HttpContext!.Response.Cookies.Append(Name(result.Status.RegistrationId), result.SessionSecret,
            CookieOptions(_clock.GetUtcNow().AddMinutes(lifetime)));
    }

    public void Clear(Guid id) => _http.HttpContext!.Response.Cookies.Delete(Name(id), CookieOptions(null));

    private CookieOptions CookieOptions(DateTimeOffset? expires) => new() {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.None,
        Path = _http.HttpContext!.Request.PathBase.Add("/api/auth/register").ToUriComponent(), IsEssential = true, Expires = expires
    };
}
