using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Users.GetRegistrationHistory;
using KanbanCore.Infrastructure.Identity;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace KanbanCore.IntegrationTests.Api;

public sealed class AdminUserRegistrationHistoryTests : ApiEndpointTestBase
{
    private const string Endpoint = "/api/admin/users/registration-history";
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime DailyStartUtc = new(2025, 12, 17, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime YearStartUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime FiveYearStartUtc = YearStartUtc.AddYears(-4);

    public AdminUserRegistrationHistoryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(HistoryDateRange.Last30Days)]
    [InlineData(HistoryDateRange.CurrentYear)]
    [InlineData(HistoryDateRange.Past5Years)]
    public async Task GetHistory_ShouldGroupAndZeroFillUtcPeriods(HistoryDateRange range)
    {
        var calculatedAt = range == HistoryDateRange.CurrentYear ? Now.AddMonths(1) : Now;
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString) { Timezone = "America/Los_Angeles" };
        await using var baseFactory = new KanbanApiFactory(connection.ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedClock(calculatedAt)))));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        var user = await RegisterAsync(client);
        Authenticate(client, admin.Token);

        var todayUtc = Now.UtcDateTime.Date;
        await using (var db = CreateAppDbContext())
        {
            var adminAccount = await db.Users.SingleAsync(account => account.UserName == "Administrator");
            db.Entry(adminAccount).Property(account => account.CreatedAt).CurrentValue = DailyStartUtc;
            var userAccount = await db.Users.SingleAsync(account => account.Id == user.UserId);
            db.Entry(userAccount).Property(account => account.CreatedAt).CurrentValue = YearStartUtc;

            AddAccount(FiveYearStartUtc.AddSeconds(-1));
            AddAccount(FiveYearStartUtc);
            AddAccount(DailyStartUtc.AddSeconds(-1));
            AddAccount(YearStartUtc.AddSeconds(-1));
            AddAccount(todayUtc, active: false);
            AddAccount(todayUtc.AddDays(1).AddSeconds(-1));
            AddAccount(todayUtc.AddDays(1));
            AddAccount(YearStartUtc.AddMonths(1));
            AddAccount(YearStartUtc.AddMonths(2));
            AddAccount(YearStartUtc.AddYears(1));
            await db.SaveChangesAsync();

            void AddAccount(DateTime createdAtUtc, bool active = true)
            {
                var account = new ApplicationUser();
                if (!active)
                    account.Deactivate();
                db.Users.Add(account).Property(item => item.CreatedAt).CurrentValue = createdAtUtc;
            }
        }

        using var deactivate = await client.DeleteAsync($"/api/admin/users/{user.UserId}");
        deactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var url = $"{Endpoint}?range={range}";
        var history = await GetJsonAsync<UserRegistrationHistoryDto>(client, url);
        history.Range.Should().Be(range);
        history.CalculatedAtUtc.Should().Be(calculatedAt.UtcDateTime);
        history.CalculatedAtUtc.Kind.Should().Be(DateTimeKind.Utc);
        history.Periods.Should().Equal(ExpectedPeriods(range));

        using var reactivate = await client.PatchAsync($"/api/admin/users/{user.UserId}/reactivate", null);
        reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterReactivation = await GetJsonAsync<UserRegistrationHistoryDto>(client, url);
        afterReactivation.Periods.Should().Equal(history.Periods);
    }

    [Theory]
    [InlineData("", HistoryDateRange.CurrentYear, 12)]
    [InlineData("?range=Last30Days", HistoryDateRange.Last30Days, 30)]
    [InlineData("?range=Past5Years", HistoryDateRange.Past5Years, 5)]
    [InlineData("?range=Last30Days&request.source=dashboard", HistoryDateRange.Last30Days, 30)]
    public async Task GetHistory_ShouldReturnZeroCountsWhenNoAccountsRegisteredInRange(
        string query, HistoryDateRange expectedRange, int periodCount)
    {
        await using var baseFactory = new KanbanApiFactory(ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedClock(Now)))));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);
        await using var db = CreateAppDbContext();
        var account = await db.Users.SingleAsync();
        db.Entry(account).Property(user => user.CreatedAt).CurrentValue = FiveYearStartUtc.AddSeconds(-1);
        await db.SaveChangesAsync();

        using var response = await client.GetAsync($"{Endpoint}{query}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var history = await response.Content.ReadFromJsonAsync<UserRegistrationHistoryDto>(JsonOptions);
        history!.Range.Should().Be(expectedRange);
        history.Periods.Should().HaveCount(periodCount).And.OnlyContain(period => period.Count == 0);
    }

    [Theory]
    [InlineData("Last7Days")]
    [InlineData("1")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetHistory_ShouldRejectInvalidRange(string range)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);

        using var response = await client.GetAsync($"{Endpoint}?range={Uri.EscapeDataString(range)}");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetHistory_ShouldRequireAnAuthenticatedActiveAdministrator()
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        using var anonymous = await client.GetAsync(Endpoint);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var user = await RegisterAsync(client);
        Authenticate(client, user.Token);
        using var nonAdmin = await client.GetAsync(Endpoint);
        nonAdmin.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);
        using var authorized = await client.GetAsync(Endpoint);
        authorized.StatusCode.Should().Be(HttpStatusCode.OK);
        await using var db = CreateAppDbContext();
        var account = await db.Users.SingleAsync(user => user.UserName == "Administrator");
        account.Deactivate();
        await db.SaveChangesAsync();

        using var inactiveAdmin = await client.GetAsync(Endpoint);
        inactiveAdmin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static IEnumerable<HistoryPeriodDto> ExpectedPeriods(HistoryDateRange range)
    {
        if (range == HistoryDateRange.Last30Days)
        {
            return Enumerable.Range(0, 30).Select(day => new HistoryPeriodDto(
                DateOnly.FromDateTime(DailyStartUtc.AddDays(day)),
                day switch { 0 or 14 or 15 => 1, 29 => 2, _ => 0 }));
        }

        if (range == HistoryDateRange.CurrentYear)
        {
            return Enumerable.Range(0, 12).Select(month => new HistoryPeriodDto(
                DateOnly.FromDateTime(YearStartUtc.AddMonths(month)),
                month switch { 0 => 4, 1 => 1, _ => 0 }));
        }

        long[] yearlyCounts = [1, 0, 0, 3, 6];
        return yearlyCounts.Select((count, year) => new HistoryPeriodDto(
            DateOnly.FromDateTime(FiveYearStartUtc.AddYears(year)), count));
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedClock(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
