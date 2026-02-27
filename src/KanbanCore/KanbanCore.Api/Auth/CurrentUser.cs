using KanbanCore.Application.Common.Abstractions;
using System.Security.Claims;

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
    }
}
