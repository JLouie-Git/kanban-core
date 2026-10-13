using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;

namespace KanbanCore.Api.Auth
{
    public sealed class CurrentUser : ICurrentUser
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public CurrentUser(IHttpContextAccessor http)
        {
            _httpContextAccessor = http;
        }

        public string UserId
        {
            get
            {
                var httpContext = _httpContextAccessor.HttpContext ??
                    throw new InvalidOperationException("No HttpContext");

                var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) ??
                    httpContext.User.FindFirstValue("sub");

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
