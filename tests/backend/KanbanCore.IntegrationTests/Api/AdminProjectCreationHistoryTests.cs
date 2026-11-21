using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using KanbanCore.Application.Common.History;
using KanbanCore.Application.Features.Admin.Projects.GetCreationHistory;
using KanbanCore.Domain.Entities;
using KanbanCore.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace KanbanCore.IntegrationTests.Api;

[Collection(IntegrationTestCollection.Name)]
public sealed class AdminProjectCreationHistoryTests : ApiEndpointTestBase
{
    private const string Endpoint = "/api/admin/projects/creation-history";
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime DailyStartUtc = new(2025, 12, 17, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime YearStartUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime FiveYearStartUtc = YearStartUtc.AddYears(-4);

    public AdminProjectCreationHistoryTests(PostgresContainerFixture postgres) : base(postgres)
    {
    }

    [Theory]
    [InlineData(HistoryDateRange.Last30Days)]
    [InlineData(HistoryDateRange.CurrentYear)]
    [InlineData(HistoryDateRange.Past5Years)]
    public async Task GetHistory_ShouldGroupAndZeroFillUtcPeriodsAcrossOwnersAndActivationStates(HistoryDateRange range)
    {
        var calculatedAt = range == HistoryDateRange.CurrentYear ? Now.AddMonths(1) : Now;
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString) { Timezone = "America/Los_Angeles" };
        await using var baseFactory = new KanbanApiFactory(connection.ConnectionString);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedClock(calculatedAt)))));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var firstOwner = await RegisterAsync(client);
        var secondOwner = await RegisterAsync(client);
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);

        var todayUtc = Now.UtcDateTime.Date;
        Guid inactiveProjectId;
        await using (var db = CreateKanbanDbContext())
        {
            AddProject(FiveYearStartUtc.AddSeconds(-1), firstOwner);
            AddProject(FiveYearStartUtc, firstOwner);
            AddProject(DailyStartUtc.AddSeconds(-1), firstOwner);
            AddProject(DailyStartUtc, firstOwner);
            AddProject(YearStartUtc.AddSeconds(-1), firstOwner);
            AddProject(YearStartUtc, firstOwner);
            inactiveProjectId = AddProject(todayUtc, secondOwner, active: false);
            AddProject(todayUtc.AddDays(1).AddSeconds(-1), firstOwner);
            AddProject(todayUtc.AddDays(1), firstOwner);
            AddProject(YearStartUtc.AddMonths(1), firstOwner);
            AddProject(YearStartUtc.AddMonths(2), firstOwner);
            AddProject(YearStartUtc.AddYears(1), firstOwner);
            await db.SaveChangesAsync();

            Guid AddProject(DateTime createdAtUtc, TestUser owner, bool active = true)
            {
                var project = new Project($"Project {createdAtUtc:yyyy-MM-dd HH:mm:ss}", "Description", owner.UserId);
                if (!active)
                    project.Deactivate();

                db.Projects.Add(project).Property(item => item.CreatedAt).CurrentValue = createdAtUtc;
                return project.Id;
            }
        }

        var url = $"{Endpoint}?range={range}";
        var history = await GetJsonAsync<ProjectCreationHistoryDto>(client, url);
        history.Range.Should().Be(range);
        history.CalculatedAtUtc.Should().Be(calculatedAt.UtcDateTime);
        history.CalculatedAtUtc.Kind.Should().Be(DateTimeKind.Utc);
        history.Periods.Should().Equal(ExpectedPeriods(range));

        using var reactivate = await client.PatchAsync($"/api/admin/projects/{inactiveProjectId}/reactivate", null);
        reactivate.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterReactivation = await GetJsonAsync<ProjectCreationHistoryDto>(client, url);
        afterReactivation.Periods.Should().Equal(history.Periods);
    }

    [Theory]
    [InlineData("", HistoryDateRange.CurrentYear, 12)]
    [InlineData("?range=Last30Days", HistoryDateRange.Last30Days, 30)]
    [InlineData("?range=Past5Years", HistoryDateRange.Past5Years, 5)]
    [InlineData("?range=Last30Days&request.source=dashboard", HistoryDateRange.Last30Days, 30)]
    public async Task GetHistory_ShouldReturnAllPeriodsForAnEmptyPlatform(
        string query, HistoryDateRange expectedRange, int periodCount)
    {
        await using var factory = new KanbanApiFactory(ConnectionString);
        using var client = CreateClient(factory);
        var admin = await LoginAsync(client, "Administrator", "Admin:12345!");
        Authenticate(client, admin.Token);

        using var response = await client.GetAsync($"{Endpoint}{query}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var history = await response.Content.ReadFromJsonAsync<ProjectCreationHistoryDto>(JsonOptions);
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
