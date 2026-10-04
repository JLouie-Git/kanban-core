using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Text.Json;

namespace KanbanCore.Api.Startup;

public static class ControllerExtensions
{
    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(
                    new System.Text.Json.Serialization.JsonStringEnumConverter());
            });
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = CreateInvalidModelStateResponse;
        });

        return services;
    }

    private static IActionResult CreateInvalidModelStateResponse(ActionContext context)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var hasJsonConversionError = context.ModelState.Any(entry =>
            entry.Value?.Errors.Any(IsJsonConversionError) == true);

        foreach (var entry in context.ModelState)
        {
            var fieldName = GetResponseFieldName(entry.Key);
            var messages = entry.Value?.Errors
                .Select(error => GetFriendlyModelStateError(entry.Key, error, hasJsonConversionError))
                .OfType<string>()
                .Where(message => !string.IsNullOrWhiteSpace(message))
                .Distinct()
                .ToArray() ?? [];

            if (messages.Length == 0)
                continue;

            var responseKey = string.IsNullOrWhiteSpace(fieldName) ? "request" : fieldName;
            errors[responseKey] = errors.TryGetValue(responseKey, out var existingMessages)
                ? existingMessages.Concat(messages).Distinct().ToArray()
                : messages;
        }

        if (errors.Count == 0)
        {
            errors["request"] = ["The request body contains invalid data."];
        }

        var problemDetails = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Instance = context.HttpContext.Request.Path
        };

        return new BadRequestObjectResult(problemDetails)
        {
            ContentTypes = { "application/problem+json" }
        };
    }

    private static string? GetFriendlyModelStateError(
        string modelStateKey,
        ModelError error,
        bool hasJsonConversionError)
    {
        if (hasJsonConversionError &&
            IsRequestRequiredError(modelStateKey, error.ErrorMessage))
        {
            return null;
        }

        if (IsJsonConversionError(error))
        {
            var fieldName = GetResponseFieldName(modelStateKey);
            return fieldName.Equals("request", StringComparison.OrdinalIgnoreCase)
                ? "The request body contains invalid data."
                : "Invalid data format.";
        }

        if (IsRequestRequiredError(modelStateKey, error.ErrorMessage))
            return "Request body is required.";

        return error.ErrorMessage;
    }

    private static bool IsJsonConversionError(ModelError error)
    {
        return error.Exception is JsonException ||
            error.ErrorMessage.Contains("The JSON value could not be converted", StringComparison.Ordinal);
    }

    private static bool IsRequestRequiredError(string modelStateKey, string errorMessage)
    {
        return modelStateKey.Equals("request", StringComparison.OrdinalIgnoreCase) &&
            errorMessage.Equals("The request field is required.", StringComparison.Ordinal);
    }

    private static string GetResponseFieldName(string modelStateKey)
    {
        if (string.IsNullOrWhiteSpace(modelStateKey) || modelStateKey == "$")
            return "request";

        var fieldName = modelStateKey.StartsWith("$.", StringComparison.Ordinal)
            ? modelStateKey[2..]
            : modelStateKey;

        var lastSeparator = fieldName.LastIndexOf('.');
        if (lastSeparator >= 0 && lastSeparator < fieldName.Length - 1)
            fieldName = fieldName[(lastSeparator + 1)..];

        return string.IsNullOrWhiteSpace(fieldName)
            ? "request"
            : char.ToLowerInvariant(fieldName[0]) + fieldName[1..];
    }
}
