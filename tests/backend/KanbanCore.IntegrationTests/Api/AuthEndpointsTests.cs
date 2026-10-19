using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using KanbanCore.Application.Features.Auth.Common;
using KanbanCore.Application.Features.Auth.Login;
using KanbanCore.Application.Features.Auth.Register;
using KanbanCore.IntegrationTests.Fixtures;
using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using KanbanCore.Application.Common.Abstractions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KanbanCore.IntegrationTests.Api
{
    [Collection(IntegrationTestCollection.Name)]
    public sealed class AuthEndpointsTests : ApiEndpointTestBase
    {
        public AuthEndpointsTests(PostgresContainerFixture postgres)
            : base(postgres)
        {
        }

        [Theory]
        [InlineData(null, 5)]
        [InlineData("00:02:00", 2)]
        [InlineData("00:10:00", 10)]
        public void AuthenticationLinkTokens_ShouldUseConfiguredLifetime(string? configuredLifetime, int expectedMinutes)
        {
            var overrides = new Dictionary<string, string?>();
            if (configuredLifetime is not null)
                overrides["Authentication:Email:TokenLifetime"] = configuredLifetime;
            using var factory = new KanbanApiFactory(ConnectionString, configurationOverrides: overrides);
            var options = factory.Services
                .GetRequiredService<IOptions<Microsoft.AspNetCore.Identity.DataProtectionTokenProviderOptions>>().Value;

            options.TokenLifespan.Should().Be(TimeSpan.FromMinutes(expectedMinutes));
        }

        [Fact]
        public async Task PasswordRecovery_RespondsWhileEmailDeliveryIsBlocked()
        {
            var sender = new BlockingRecoveryEmailSender();
            await using var baseFactory = new KanbanApiFactory(ConnectionString);
            await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.Replace(ServiceDescriptor.Singleton<IEmailSender>(sender))));
            using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            var account = await RegisterAsync(client);
            using var unverified = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = account.Email });
            unverified.StatusCode.Should().Be(HttpStatusCode.OK);
            using (var scope = factory.Services.CreateScope()) {
                var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<KanbanCore.Infrastructure.Identity.ApplicationUser>>();
                var user = (await users.FindByIdAsync(account.UserId))!;
                user.EmailConfirmed = true;
                (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
            }
            try {
                using var eligible = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = account.Email })
                    .WaitAsync(TimeSpan.FromSeconds(10));
                eligible.StatusCode.Should().Be(HttpStatusCode.OK);
                await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                sender.Release.Task.IsCompleted.Should().BeFalse();
                using var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "unknown@example.test" })
                    .WaitAsync(TimeSpan.FromSeconds(10));
                unknown.StatusCode.Should().Be(eligible.StatusCode);
                (await unknown.Content.ReadAsStringAsync()).Should().Be(await eligible.Content.ReadAsStringAsync());
                (await unverified.Content.ReadAsStringAsync()).Should().Be(await eligible.Content.ReadAsStringAsync());
            } finally {
                sender.Release.TrySetResult();
            }
        }

        private sealed class BlockingRecoveryEmailSender : IEmailSender
        {
            public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PasswordRecovery_RejectsInvalidOrExpiredTokens_AndInvalidatesSessions(bool expired)
        {
            await using var factory = new KanbanApiFactory(ConnectionString,
                configurationOverrides: new Dictionary<string, string?> {
                    ["RateLimiting:Auth:PasswordRecovery:PermitLimit"] = "20"
                });
            using var client = CreateClient(factory);
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
            var account = await RegisterAsync(client);
            string token;
            string email;
            using (var scope = factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<KanbanCore.Infrastructure.Identity.ApplicationUser>>();
                var user = (await users.FindByIdAsync(account.UserId))!;
                email = user.Email!;
                user.EmailConfirmed = true;
                (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
                token = await users.GeneratePasswordResetTokenAsync(user);
            }
            using var request = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email });
            using var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "missing@example.test" });
            request.StatusCode.Should().Be(HttpStatusCode.OK);
            (await unknown.Content.ReadAsStringAsync()).Should().Be(await request.Content.ReadAsStringAsync());
            var tokenOptions = factory.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Identity.DataProtectionTokenProviderOptions>>().Value;
            var lifespan = tokenOptions.TokenLifespan;
            if (expired) tokenOptions.TokenLifespan = TimeSpan.FromSeconds(-1);
            using var invalid = await client.PostAsJsonAsync("/api/auth/reset-password",
                new { userId = account.UserId, token = expired ? token : "invalid", newPassword = "Recovered123!" });
            invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            tokenOptions.TokenLifespan = lifespan;
            using var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
                new { userId = account.UserId, token, newPassword = "Recovered123!" });
            reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
            Authenticate(client, account.Token);
            using var oldAccess = await client.GetAsync("/api/me");
            oldAccess.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            using var oldSession = await client.PostAsync("/api/auth/refresh", null);
            oldSession.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await oldSession.Content.ReadAsStringAsync()).Should().Contain("Invalid refresh token.");
            using var oldPassword = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));
            oldPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            using var newPassword = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Recovered123!"));
            newPassword.StatusCode.Should().Be(HttpStatusCode.OK);
            var newSession = (await newPassword.Content.ReadFromJsonAsync<AuthResponse>())!;
            Authenticate(client, newSession.Token);
            using var newAccess = await client.GetAsync("/api/me");
            newAccess.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public async Task EmailVerification_ShouldConfirmWithoutBlockingLogin_AndConcealRequestEligibility()
        {
            await using var factory = new KanbanApiFactory(ConnectionString,
                configurationOverrides: new Dictionary<string, string?>
                {
                    ["RateLimiting:Auth:EmailVerification:PermitLimit"] = "10"
                });
            using var client = CreateClient(factory);
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
            var email = $"verify-{Guid.NewGuid():N}@example.test";
            await SeedAccountAsync(email, $"verify-{Guid.NewGuid():N}"[..20]);
            using var firstLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));
            firstLogin.StatusCode.Should().Be(HttpStatusCode.OK);
            using var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));
            login.StatusCode.Should().Be(HttpStatusCode.OK);

            using var anonymous = await client.PostAsync("/api/me/email-verification", null);
            anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
            Authenticate(client, auth.Token);
            using var request = await client.PostAsync("/api/me/email-verification", null);
            using var unknown = await client.PostAsJsonAsync("/api/me/email-verification", new { email = "unknown@example.test" });
            request.StatusCode.Should().Be(HttpStatusCode.Accepted);
            unknown.StatusCode.Should().Be(request.StatusCode);
            (await unknown.Content.ReadAsStringAsync()).Should().Be(await request.Content.ReadAsStringAsync());

            using var scope = factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<KanbanCore.Infrastructure.Identity.ApplicationUser>>();
            var user = (await users.FindByEmailAsync(email))!;
            user.EmailConfirmed.Should().BeFalse();
            var token = await users.GenerateEmailConfirmationTokenAsync(user);
            using var invalid = await client.PostAsJsonAsync("/api/auth/confirm-email", new { userId = user.Id, token = "invalid" });
            invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using var confirm = await client.PostAsJsonAsync("/api/auth/confirm-email", new { userId = user.Id, token });
            confirm.StatusCode.Should().Be(HttpStatusCode.NoContent);
            using var verified = await client.PostAsync("/api/me/email-verification", null);
            verified.StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await verified.Content.ReadAsStringAsync()).Should().Be(await request.Content.ReadAsStringAsync());
            scope.ServiceProvider.GetRequiredService<AppDbContext>().ChangeTracker.Clear();
            (await users.FindByEmailAsync(email))!.EmailConfirmed.Should().BeTrue();
            var profile = await client.GetFromJsonAsync<KanbanCore.Application.Features.Me.GetMyProfile.GetMyProfileResponse>("/api/me");
            profile!.EmailConfirmed.Should().BeTrue();
        }

        [Theory]
        [InlineData("POST", "/auth/logout")]
        [InlineData("GET", "/me")]
        [InlineData("GET", "/admin/users")]
        [InlineData("GET", "/admin/projects")]
        public async Task LegacyApiRoutes_ShouldNotBeExposed(string method, string route)
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            using var request = new HttpRequestMessage(new HttpMethod(method), route);

            using var response = await client.SendAsync(request);

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Theory]
        [InlineData(false, HttpStatusCode.Unauthorized)]
        [InlineData(true, HttpStatusCode.BadRequest)]
        public async Task ConfirmEmail_RejectsAnonymousAndDifferentAccounts(bool signedInAsOtherAccount, HttpStatusCode expected)
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);
            var owner = await RegisterAsync(client);
            string token;
            using (var scope = factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<KanbanCore.Infrastructure.Identity.ApplicationUser>>();
                token = await users.GenerateEmailConfirmationTokenAsync((await users.FindByIdAsync(owner.UserId))!);
            }
            if (signedInAsOtherAccount)
            {
                var other = await RegisterAsync(client);
                Authenticate(client, other.Token);
            }
            using var response = await client.PostAsJsonAsync("/api/auth/confirm-email", new { userId = owner.UserId, token });
            response.StatusCode.Should().Be(expected);
            using var verificationScope = factory.Services.CreateScope();
            var db = verificationScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Users.SingleAsync(u => u.Id == owner.UserId)).EmailConfirmed.Should().BeFalse();
        }

        [Theory]
        [InlineData(7)]
        [InlineData(30)]
        public async Task AuthEndpoints_ShouldUseConfiguredLifetimeForCookiesAndStoredTokens(int lifetimeDays)
        {
            await using var factory = new KanbanApiFactory(ConnectionString,
                configurationOverrides: new Dictionary<string, string?>
                {
                    ["Authentication:RefreshToken:LifetimeDays"] = lifetimeDays.ToString()
                });
            using var client = CreateClient(factory);
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
            var unique = Guid.NewGuid().ToString("N");
            var username = $"lifetime-{unique}"[..16];
            var expectedExpiration = DateTimeOffset.UtcNow.AddDays(lifetimeDays);

            await SeedAccountAsync($"lifetime-{unique}@example.test", username);
            using var firstLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, Password));
            firstLogin.StatusCode.Should().Be(HttpStatusCode.OK);
            using var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, Password));
            login.StatusCode.Should().Be(HttpStatusCode.OK);
            using var refresh = await client.PostAsync("/api/auth/refresh", null);
            refresh.StatusCode.Should().Be(HttpStatusCode.OK);

            foreach (var response in new[] { firstLogin, login, refresh })
            {
                var cookies = response.Headers.GetValues("Set-Cookie")
                    .Select(header => SetCookieHeaderValue.Parse(header)).ToArray();
                var legacyCookie = cookies.Should().ContainSingle(c => c.Path == "/").Subject;
                legacyCookie.Value.ToString().Should().BeEmpty();
                legacyCookie.Expires.Should().Be(DateTimeOffset.UnixEpoch);
                var cookie = cookies.Should().ContainSingle(c => c.Path == "/api/auth").Subject;
                cookie.Expires.Should().BeCloseTo(expectedExpiration, TimeSpan.FromSeconds(30));
                cookie.Path.ToString().Should().Be("/api/auth");
                cookie.HttpOnly.Should().BeTrue();
                cookie.Secure.Should().BeTrue();
                cookie.SameSite.Should().Be(SameSiteMode.None);
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tokens = await db.RefreshTokens.AsNoTracking().ToListAsync();
            tokens.Should().HaveCount(3);
            tokens.Should().AllSatisfy(token =>
                token.ExpiresAt.Should().BeCloseTo(expectedExpiration.UtcDateTime, TimeSpan.FromSeconds(30)));
        }

        [Fact]
        public async Task AuthEndpoints_ShouldLoginByEmailAndUsernameThroughHttp()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            var unique = Guid.NewGuid().ToString("N");
            var email = $"user-{unique}@example.test";
            var username = $"user-{unique}"[..16];

            await SeedAccountAsync(email, username);
            var firstLogin = await PostJsonAsync<AuthResponse>(
                client,
                "/api/auth/login",
                new LoginRequest(email, Password));

            firstLogin.Token.Should().NotBeNullOrWhiteSpace();

            var login = await PostJsonAsync<AuthResponse>(
                client,
                "/api/auth/login",
                new LoginRequest(username, Password));

            login.Token.Should().NotBeNullOrWhiteSpace();
        }

        [Theory]
        [InlineData("/api/auth/logout")]
        [InlineData("/api/me/change-password")]
        public async Task AuthEndpoints_ShouldRefreshAndClearCookiesBehindPrefixedProxy(string cleanupRoute)
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = factory.CreateClient(new()
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
                AllowAutoRedirect = false
            });
            client.DefaultRequestHeaders.Add("Origin", "https://localhost");
            client.DefaultRequestHeaders.Add("X-Forwarded-Prefix", "/kanban");
            var cookies = new CookieContainer();
            cookies.SetCookies(client.BaseAddress!, "kanban_core_refresh_token=legacy-token; path=/; secure; httponly");
            var unique = Guid.NewGuid().ToString("N");
            var username = $"prefix-{unique}"[..16];

            async Task<HttpResponseMessage> SendThroughProxy(string route, object? payload = null)
            {
                // The proxy strips /kanban before forwarding the request to the API.
                var externalUri = new Uri(client.BaseAddress!, "/kanban" + route);
                using var request = new HttpRequestMessage(HttpMethod.Post, route);
                if (payload is not null)
                    request.Content = JsonContent.Create(payload);
                var cookieHeader = cookies.GetCookieHeader(externalUri);
                if (cookieHeader.Length > 0)
                    request.Headers.Add("Cookie", cookieHeader);
                var response = await client.SendAsync(request);
                if (response.Headers.TryGetValues("Set-Cookie", out var headers))
                    foreach (var header in headers)
                        cookies.SetCookies(externalUri, header);
                return response;
            }

            await SeedAccountAsync($"prefix-{unique}@example.test", username);
            using var firstLogin = await SendThroughProxy("/api/auth/login", new LoginRequest(username, Password));
            firstLogin.StatusCode.Should().Be(HttpStatusCode.OK);
            using var login = await SendThroughProxy("/api/auth/login", new LoginRequest(username, Password));
            login.StatusCode.Should().Be(HttpStatusCode.OK);
            cookies.GetCookieHeader(new Uri(client.BaseAddress!, "/kanban/api/auth/refresh")).Should().NotBeEmpty();
            cookies.GetCookieHeader(new Uri(client.BaseAddress!, "/kanban/api/projects")).Should().BeEmpty();
            cookies.GetCookieHeader(new Uri(client.BaseAddress!, "/api/auth/refresh")).Should().BeEmpty();

            using var refresh = await SendThroughProxy("/api/auth/refresh");
            refresh.StatusCode.Should().Be(HttpStatusCode.OK);
            var auth = await refresh.Content.ReadFromJsonAsync<AuthResponse>();
            Authenticate(client, auth!.Token);
            using var cleanup = await SendThroughProxy(cleanupRoute, cleanupRoute == "/api/me/change-password"
                ? new KanbanCore.Application.Features.Me.ChangePassword.ChangeMyPasswordRequest(Password, ChangedPassword)
                : null);
            cleanup.StatusCode.Should().Be(HttpStatusCode.NoContent);
            cookies.GetCookieHeader(new Uri(client.BaseAddress!, "/kanban/api/auth/refresh")).Should().BeEmpty();
        }

        [Theory]
        [InlineData("10.20.30.40", "/kanban/api/auth")]
        [InlineData("203.0.113.25", "/api/auth")]
        public async Task ForwardedPrefix_ShouldOnlyBeUsedFromTrustedProxy(string remoteIp, string expectedCookiePath)
        {
            await using var factory = new KanbanApiFactory(ConnectionString,
                configurationOverrides: new Dictionary<string, string?>
                {
                    ["ForwardedHeaders:KnownProxies:0"] = "10.20.30.40"
                });
            var response = await factory.Server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
                context.Request.Scheme = "https";
                context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
                context.Request.Method = "POST";
                context.Request.Path = "/api/auth/logout";
                context.Request.Headers.Origin = "https://localhost";
                context.Request.Headers["X-Forwarded-Prefix"] = "/kanban";
            });

            response.Response.StatusCode.Should().Be(204);
            var cookies = response.Response.Headers.SetCookie.Select(header => SetCookieHeaderValue.Parse(header!));
            cookies.Should().ContainSingle(cookie => cookie.Path == expectedCookiePath);
        }

        [Fact]
        public async Task Register_ShouldHonorForwardedSchemeAndHost_ForSameOriginDeployment()
        {
            await using var factory = new KanbanApiFactory(ConnectionString, environmentName: "Production",
                configurationOverrides: new Dictionary<string, string?>
                {
                    ["AllowedHosts"] = "internal-api;kanban.example.test"
                });
            using var client = factory.CreateClient(new()
            {
                AllowAutoRedirect = false,
                BaseAddress = new Uri("http://internal-api")
            });
            var unique = Guid.NewGuid().ToString("N");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
            {
                Content = JsonContent.Create(new RegisterRequest(
                    $"proxy-{unique}@example.test",
                    $"proxy-{unique}"[..16],
                    Password))
            };
            request.Headers.Add("Origin", "https://kanban.example.test");
            request.Headers.Add("X-Forwarded-Proto", "https");
            request.Headers.Add("X-Forwarded-Host", "kanban.example.test");

            using var response = await client.SendAsync(request);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public void ForwardedHeaders_ShouldLoadConfiguredNonLoopbackProxiesAndNetworks()
        {
            var configuration = new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = "10.20.30.40",
                ["ForwardedHeaders:KnownNetworks:0"] = "172.16.0.0/12"
            };
            using var factory = new KanbanApiFactory(
                ConnectionString,
                environmentName: "Production",
                configuration);

            var options = factory.Services
                .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
                .Value;

            options.KnownProxies.Should().Contain(IPAddress.Parse("10.20.30.40"));
            options.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("172.16.0.0/12"));
        }

        [Theory]
        [InlineData("/api/auth/login", "Login")]
        [InlineData("/api/auth/register", "Register")]
        [InlineData("/api/auth/refresh", "Refresh")]
        public async Task AuthEndpoint_ShouldReturnTooManyRequests_WhenClientExceedsPolicy(
            string endpoint,
            string policyName)
        {
            var configuration = new Dictionary<string, string?>
            {
                [$"RateLimiting:Auth:{policyName}:PermitLimit"] = "1",
                [$"RateLimiting:Auth:{policyName}:WindowSeconds"] = "60"
            };
            await using var factory = new KanbanApiFactory(ConnectionString, configurationOverrides: configuration);
            using var client = CreateClient(factory);

            using var firstResponse = await SendEmptyAuthRequestAsync(client, endpoint);
            using var limitedResponse = await SendEmptyAuthRequestAsync(client, endpoint);

            firstResponse.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
            firstResponse.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
            limitedResponse.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            limitedResponse.Headers.RetryAfter.Should().NotBeNull();
        }

        [Fact]
        public async Task UnrelatedEndpoint_ShouldNotBeLimited_WhenAuthPolicyIsExhausted()
        {
            var configuration = new Dictionary<string, string?>
            {
                ["RateLimiting:Auth:Login:PermitLimit"] = "1",
                ["RateLimiting:Auth:Login:WindowSeconds"] = "60"
            };
            await using var factory = new KanbanApiFactory(ConnectionString, configurationOverrides: configuration);
            using var client = CreateClient(factory);

            using var firstLogin = await SendEmptyAuthRequestAsync(client, "/api/auth/login");
            using var limitedLogin = await SendEmptyAuthRequestAsync(client, "/api/auth/login");
            using var unrelatedResponse = await client.GetAsync("/api/projects");

            limitedLogin.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            unrelatedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task Logout_ShouldRemainAvailable_BeyondFormerRateLimit()
        {
            await using var factory = new KanbanApiFactory(ConnectionString);
            using var client = CreateClient(factory);

            for (var attempt = 0; attempt < 31; attempt++)
            {
                using var response = await SendEmptyAuthRequestAsync(client, "/api/auth/logout");

                response.StatusCode.Should().Be(HttpStatusCode.NoContent);
            }
        }

        [Fact]
        public async Task ChangePassword_ShouldReturnTooManyRequests_WhenUserExceedsPolicy()
        {
            var configuration = new Dictionary<string, string?>
            {
                ["RateLimiting:Auth:ChangePassword:PermitLimit"] = "1",
                ["RateLimiting:Auth:ChangePassword:WindowSeconds"] = "60"
            };
            await using var factory = new KanbanApiFactory(ConnectionString, configurationOverrides: configuration);
            using var client = CreateClient(factory);
            var firstUser = await RegisterAsync(client);
            var secondUser = await RegisterAsync(client);
            Authenticate(client, firstUser.Token);

            using var firstResponse = await SendEmptyAuthRequestAsync(client, "/api/me/change-password");
            using var limitedResponse = await SendEmptyAuthRequestAsync(client, "/api/me/change-password");
            Authenticate(client, secondUser.Token);
            using var otherUserResponse = await SendEmptyAuthRequestAsync(client, "/api/me/change-password");

            firstResponse.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
            firstResponse.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
            limitedResponse.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            limitedResponse.Headers.RetryAfter.Should().NotBeNull();
            otherUserResponse.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
            otherUserResponse.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
        }

        private static async Task<HttpResponseMessage> SendEmptyAuthRequestAsync(
            HttpClient client,
            string endpoint)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new { })
            };
            request.Headers.Add("Origin", "http://localhost:5173");

            return await client.SendAsync(request);
        }
    }
}
