using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace KanbanCore.Api.Auth;

public sealed class RegistrationCookie(IHttpContextAccessor http, IOptions<RegistrationOptions> options, TimeProvider clock)
{
    public static string Name(Guid id) => "__Secure-kanbancore-registration-" + id.ToString("N");
    public string Read(Guid id) => http.HttpContext!.Request.Cookies[Name(id)] ?? string.Empty;

    public void Set(RegistrationStartResult result)
    {
        // Cover every resend grace period and the completion window; server-side deadlines remain authoritative.
        var windows = (options.Value.MaxOtpResends + 1) * (options.Value.MaxOtpResends + 2) / 2;
        var lifetime = options.Value.OtpLifetimeMinutes * windows + options.Value.SessionLifetimeMinutes;
        http.HttpContext!.Response.Cookies.Append(Name(result.Status.RegistrationId), result.SessionSecret,
            CookieOptions(clock.GetUtcNow().AddMinutes(lifetime)));
    }

    public void Clear(Guid id) => http.HttpContext!.Response.Cookies.Delete(Name(id), CookieOptions(null));

    private CookieOptions CookieOptions(DateTimeOffset? expires) => new() {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.None,
        Path = http.HttpContext!.Request.PathBase.Add("/api/auth/register").ToUriComponent(), IsEssential = true, Expires = expires
    };
}
