using KanbanCore.Application.Common.Exceptions;
using Microsoft.AspNetCore.Diagnostics;

namespace KanbanCore.Api.Startup;

public static class ExceptionHandlingExtensions
{
    public static WebApplication UseApiExceptionHandling(this WebApplication app)
    {
        var errorApp = ((IApplicationBuilder)app).New();
        // Exception handling clears response headers; restore the same HSTS policy.
        if (app.Environment.IsProduction())
            errorApp.UseProductionHsts(app.Configuration);

        // Map handled failures to the existing public status and error response.
        async Task WriteErrorResponseAsync(HttpContext context)
        {
            var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;

            context.Response.ContentType = "application/json";

            var statusCode = exception switch {
                NotFoundException => StatusCodes.Status404NotFound,

                ArgumentException => StatusCodes.Status400BadRequest,
                InvalidInputException => StatusCodes.Status400BadRequest,
                IdentityOperationException => StatusCodes.Status400BadRequest,
                InvalidOperationException => StatusCodes.Status400BadRequest,

                InvalidCredentialsException => StatusCodes.Status401Unauthorized,
                UnauthorizedAccessException => StatusCodes.Status403Forbidden,
                ForbiddenException => StatusCodes.Status403Forbidden,

                IdentityConflictException => StatusCodes.Status409Conflict,
                ConflictException => StatusCodes.Status409Conflict,
                ConcurrencyException => StatusCodes.Status409Conflict,

                _ => StatusCodes.Status500InternalServerError
            };

            context.Response.StatusCode = statusCode;

            var message = statusCode >= 500
                ? "An unexpected error occurred."
                : exception?.Message ?? "An error occurred.";
            await context.Response.WriteAsJsonAsync(new { error = message });
        }

        errorApp.Run(WriteErrorResponseAsync);

        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = errorApp.Build(),
            SuppressDiagnosticsCallback = context => context.Exception is ExpectedApplicationException
                && context.HttpContext.Response.StatusCode < StatusCodes.Status500InternalServerError
        });

        return app;
    }
}
