using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class StoreLocationSettingsTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public StoreLocationSettingsTests(TestAppFactory factory) => _factory = factory;

    private string GenerateManagerToken()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();

        int userId = 995;
        var existing = db.Users.Find(userId);
        if (existing == null)
        {
            var user = new User
            {
                Id = userId,
                Username = "mgr_loc_test",
                Email = "mgr_loc@test.local",
                FullName = "Manager Loc",
                PasswordHash = Hashing.Hash("password123"),
                Role = UserRole.Manager,
                IsOwner = true
            };
            db.Users.Add(user);
            db.SaveChanges();
        }
        var dbUser = db.Users.Find(userId)!;
        return ticketService.IssueAccessToken(dbUser);
    }

    [Fact]
    public async Task UpdateStoreLocation_ChangesLatLon_ClearsForecastWeatherDailies()
    {
        var client = _factory.CreateClient();
        var token = GenerateManagerToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Seed weather forecast with unique date
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targetDate = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddDays(1), DateTimeKind.Utc);
            var existing = await db.WeatherDailies.FirstOrDefaultAsync(w => w.Date == targetDate && w.Kind == "Forecast" && w.Source == "OpenMeteo");
            if (existing == null)
            {
                db.WeatherDailies.Add(new WeatherDaily
                {
                    Date = targetDate,
                    Kind = "Forecast",
                    TempMax = 35m,
                    TempMin = 25m,
                    PrecipSum = 0m,
                    GustMax = 10m,
                    Source = "OpenMeteo",
                    FetchedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }
        }

        // 2. Update location with different coordinates
        var resp = await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 10.80,
            longitude = 106.70,
            province = "TP. Hồ Chí Minh",
            locationSource = "gps"
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        // 3. Verify forecast WeatherDailies cleared for today >= date
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var todayVn = DateTime.UtcNow.AddHours(7).Date;
            var count = await db.WeatherDailies.CountAsync(w => w.Kind == "Forecast" && w.Date >= todayVn);
            Assert.Equal(0, count);
        }
    }

    [Fact]
    public async Task UpdateStoreLocation_SameLatLon_PreservesForecastWeatherDailies()
    {
        var client = _factory.CreateClient();
        var token = GenerateManagerToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Set initial location
        await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 10.76,
            longitude = 106.66,
            province = "TP. Hồ Chí Minh",
            locationSource = "gps"
        });

        // Seed weather forecast with unique date
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targetDate = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddDays(2), DateTimeKind.Utc);
            var existing = await db.WeatherDailies.FirstOrDefaultAsync(w => w.Date == targetDate && w.Kind == "Forecast" && w.Source == "OpenMeteo");
            if (existing == null)
            {
                db.WeatherDailies.Add(new WeatherDaily
                {
                    Date = targetDate,
                    Kind = "Forecast",
                    TempMax = 35m,
                    TempMin = 25m,
                    PrecipSum = 0m,
                    GustMax = 10m,
                    Source = "OpenMeteo",
                    FetchedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }
        }

        // Update location with same coordinates
        var resp = await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 10.76,
            longitude = 106.66,
            province = "TP. Hồ Chí Minh",
            locationSource = "gps"
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        // Verify forecast WeatherDailies preserved
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targetDate = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddDays(2), DateTimeKind.Utc);
            var found = await db.WeatherDailies.AnyAsync(w => w.Date == targetDate && w.Kind == "Forecast");
            Assert.True(found);
        }
    }

    [Fact]
    public async Task UpdateStoreLocation_OnlyProvince_PreservesForecastWeatherDailies()
    {
        var client = _factory.CreateClient();
        var token = GenerateManagerToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Set initial location with coordinates
        await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 10.76,
            longitude = 106.66,
            province = "TP. Hồ Chí Minh",
            locationSource = "gps"
        });

        // Seed weather forecast with unique date
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targetDate = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddDays(3), DateTimeKind.Utc);
            var existing = await db.WeatherDailies.FirstOrDefaultAsync(w => w.Date == targetDate && w.Kind == "Forecast" && w.Source == "OpenMeteo");
            if (existing == null)
            {
                db.WeatherDailies.Add(new WeatherDaily
                {
                    Date = targetDate,
                    Kind = "Forecast",
                    TempMax = 35m,
                    TempMin = 25m,
                    PrecipSum = 0m,
                    GustMax = 10m,
                    Source = "OpenMeteo",
                    FetchedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }
        }

        // Update location with ONLY province (latitude and longitude omitted/null)
        var resp = await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            province = "Hà Nội",
            locationSource = "manual"
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        // Verify forecast WeatherDailies preserved because lat/lon were not changed
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targetDate = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7).Date.AddDays(3), DateTimeKind.Utc);
            var found = await db.WeatherDailies.AnyAsync(w => w.Date == targetDate && w.Kind == "Forecast");
            Assert.True(found);
        }
    }
}
