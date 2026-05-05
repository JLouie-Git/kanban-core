using Microsoft.AspNetCore.Authentication.JwtBearer;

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
            try
            {
                await _validator.ValidateAsync(context.Principal!);
            }
            catch (UnauthorizedAccessException ex)
            {
                context.Fail(ex.Message);
            }
        }
    }
}
