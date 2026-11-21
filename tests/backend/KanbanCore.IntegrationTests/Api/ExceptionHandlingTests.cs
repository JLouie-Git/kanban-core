using System.Collections.Concurrent;
using System.Net;
using FluentAssertions;
using KanbanCore.Api.Startup;
using KanbanCore.Application.Common.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace KanbanCore.IntegrationTests.Api;

public class ExceptionHandlingTests
{
    public static TheoryData<Exception, HttpStatusCode, bool> Exceptions => new()
    {
        { new InvalidCredentialsException("Invalid credentials."), HttpStatusCode.Unauthorized, true },
        { new InvalidInputException("Invalid input."), HttpStatusCode.BadRequest, true },
        { new ForbiddenException("Forbidden."), HttpStatusCode.Forbidden, true },
        { new NotFoundException("Not found."), HttpStatusCode.NotFound, true },
        { new IdentityConflictException("Identity conflict."), HttpStatusCode.Conflict, true },
        { new ConflictException("Conflict."), HttpStatusCode.Conflict, true },
        { new ConcurrencyException("Stale version."), HttpStatusCode.Conflict, true },
        { new IdentityOperationException("Operation failed."), HttpStatusCode.BadRequest, false },
        { new ColumnOrderAllocationException(), HttpStatusCode.InternalServerError, false },
        { new InvalidOperationException("Operation failed."), HttpStatusCode.BadRequest, false },
        { new ArgumentException("Invalid argument."), HttpStatusCode.BadRequest, false },
        { new UnauthorizedAccessException("Access denied."), HttpStatusCode.Forbidden, false },
        { new Exception("Internal details."), HttpStatusCode.InternalServerError, false },
        { new UnmappedExpectedException(), HttpStatusCode.InternalServerError, false }
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task HandledExceptions_ShouldPreserveResponsesAndOnlySuppressAllowlistedDiagnostics(
        Exception exception, HttpStatusCode status, bool suppressDiagnostics)
    {
        var logs = new RecordingLoggerProvider();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        await using var app = builder.Build();
        app.UseApiExceptionHandling();
        app.Run(context =>
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("KanbanCore.Security")
                .LogWarning(new EventId(1000), "AuthenticationFailed Rejected");
            throw exception;
        });
        await app.StartAsync();

        using var response = await app.GetTestClient().GetAsync("/api/auth/login");

        response.StatusCode.Should().Be(status);
        var message = (int)status >= 500 ? "An unexpected error occurred." : exception.Message;
        (await response.Content.ReadAsStringAsync()).Should().Be(
            System.Text.Json.JsonSerializer.Serialize(new { error = message }));
        logs.Entries.Should().Contain(entry => entry.Category == "KanbanCore.Security" && entry.EventId.Id == 1000);
        var diagnostics = logs.Entries.Where(entry =>
            entry.Category.StartsWith("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", StringComparison.Ordinal)
            && entry.Level == LogLevel.Error && entry.EventId.Id == 1).ToList();
        if (suppressDiagnostics)
            diagnostics.Should().BeEmpty();
        else
            diagnostics.Should().ContainSingle().Which.Exception.Should().BeSameAs(exception);
    }

    private sealed record LogEntry(string Category, LogLevel Level, EventId EventId, Exception? Exception);

    private sealed class UnmappedExpectedException : ExpectedApplicationException
    {
        public UnmappedExpectedException() : base("Unmapped rejection.")
        {
        }
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, Entries);
        public void Dispose() { }
    }

    private sealed class RecordingLogger : ILogger
    {
        private readonly string _category;
        private readonly ConcurrentQueue<LogEntry> _entries;

        public RecordingLogger(string category, ConcurrentQueue<LogEntry> entries)
        {
            _category = category;
            _entries = entries;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => _entries.Enqueue(new(_category, logLevel, eventId, exception));
    }
}
