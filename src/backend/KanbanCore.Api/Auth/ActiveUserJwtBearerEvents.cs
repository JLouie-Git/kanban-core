using Microsoft.AspNetCore.Authentication.JwtBearer;
using KanbanCore.Api.Realtime;

namespace KanbanCore.Api.Auth
{
    public sealed class ActiveUserJwtBearerEvents : JwtBearerEvents
    {
        private readonly ActiveUserTokenValidator _validator;

        public ActiveUserJwtBearerEvents(ActiveUserTokenValidator validator)
        {
            _validator = validator;
        }

        public override async Task TokenValidated(TokenValidatedContext context)
        {
            try {
                await _validator.ValidateAsync(context.Principal!);
            } catch (UnauthorizedAccessException ex) {
                context.Fail(ex.Message);
            }
        }

        public override Task MessageReceived(MessageReceivedContext context)
        {
            // Browser WebSockets/SSE cannot set the Authorization header.
            // Restrict query tokens to this endpoint, leaving every REST authentication path unchanged.
            if (context.Request.Path == KanbanHub.Endpoint &&
                (context.HttpContext.WebSockets.IsWebSocketRequest ||
                 context.Request.Headers.Accept.Any(value =>
                     value?.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase) == true)))
            {
                var token = context.Request.Query["access_token"].ToString();
                if (!string.IsNullOrWhiteSpace(token))
                    context.Token = token;
            }
            return Task.CompletedTask;
        }
    }
}
