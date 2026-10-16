using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Api.Auth
{
    public sealed class CurrentUser : ICurrentUser
    {
        private readonly IHttpContextAccessor _http;

        public CurrentUser(IHttpContextAccessor http)
        {
            _http = http;
        }

        public string UserId
        {
            get
            {
                var ctx = _http.HttpContext ??
                    throw new InvalidOperationException("No HttpContext");

                var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ??
                    ctx.User.FindFirstValue("sub");

                if (string.IsNullOrEmpty(userId))
                    throw new UnauthorizedAccessException("UserId claim not found.");

                return userId;
            }
        }

        public string GetUserId(AuthResponse token)
        {
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);
            var userId = jwt.Claims.FirstOrDefault(x => x.Type == ClaimTypes.NameIdentifier)?.Value
                ?? jwt.Claims.FirstOrDefault(x => x.Type == JwtRegisteredClaimNames.Sub)?.Value;

            if (string.IsNullOrWhiteSpace(userId))
                throw new UnauthorizedAccessException("UserId claim not found.");

            return userId;
        }
    }
}
