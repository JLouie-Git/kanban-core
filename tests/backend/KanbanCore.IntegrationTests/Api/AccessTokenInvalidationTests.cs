using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Me.ChangePassword;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.Infrastructure.Services;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class AccessTokenInvalidationTests : ApiEndpointTestBase
{
    public AccessTokenInvalidationTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TokensIssuedAfterPasswordUpdate_RejectCredentialsValidatedBeforeIt(bool reset, bool refresh)
    {
        var gate = new IssuanceGate();
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IJwtTokenService>(provider => new DelayedTokenIssuer(
                new JwtTokenService(provider.GetRequiredService<IConfiguration>(),
                    provider.GetRequiredService<UserManager<ApplicationUser>>()), gate)))));
        using var issuingClient = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var passwordClient = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        issuingClient.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
        passwordClient.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
        var account = await RegisterAsync(issuingClient);
        Authenticate(passwordClient, account.Token);
        string resetToken;
        using (var scope = factory.Services.CreateScope()) {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(account.UserId))!;
            user.EmailConfirmed = true;
            (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
            resetToken = await users.GeneratePasswordResetTokenAsync(user);
        }

        gate.UserId = account.UserId;
        var issuingRequest = refresh
            ? issuingClient.PostAsync("/api/auth/refresh", null)
            : issuingClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(account.Email, Password));
        try {
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var passwordUpdate = reset
                ? await passwordClient.PostAsJsonAsync("/api/auth/reset-password",
                    new { userId = account.UserId, token = resetToken, newPassword = ChangedPassword })
                : await passwordClient.PostAsJsonAsync("/api/me/change-password", new ChangeMyPasswordRequest(Password, ChangedPassword));
            passwordUpdate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        } finally {
            gate.Release.TrySetResult();
        }

        using var issued = await issuingRequest.WaitAsync(TimeSpan.FromSeconds(10));
        issued.StatusCode.Should().Be(HttpStatusCode.OK);
        var staleSession = (await issued.Content.ReadFromJsonAsync<AuthResponse>())!;
        Authenticate(issuingClient, staleSession.Token);
        using var staleAccess = await issuingClient.GetAsync("/api/me");
        staleAccess.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var staleRefresh = await issuingClient.PostAsync("/api/auth/refresh", null);
        staleRefresh.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var newSession = await LoginAsync(passwordClient, account.Email, ChangedPassword);
        Authenticate(passwordClient, newSession.Token);
        using var newAccess = await passwordClient.GetAsync("/api/me");
        newAccess.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class IssuanceGate
    {
        public string? UserId { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class DelayedTokenIssuer : IJwtTokenService
    {
        private readonly IJwtTokenService _tokens;
        private readonly IssuanceGate _gate;

        public DelayedTokenIssuer(IJwtTokenService tokens, IssuanceGate gate)
        {
            _tokens = tokens;
            _gate = gate;
        }

        public Task<AuthResponse> CreateTokenAsync(string userId, string email, string userName, IEnumerable<string> roles) =>
            _tokens.CreateTokenAsync(userId, email, userName, roles);

        public async Task<AuthResponse> CreateTokenAsync(string userId, string email, string userName,
            IEnumerable<string> roles, string securityStamp)
        {
            if (userId == _gate.UserId && !_gate.Release.Task.IsCompleted) {
                _gate.Started.TrySetResult();
                await _gate.Release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            return await _tokens.CreateTokenAsync(userId, email, userName, roles, securityStamp);
        }
    }
}
