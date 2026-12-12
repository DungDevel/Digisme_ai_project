using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class WeatherConditionEvaluatorTests
{
    [Fact]
    public void Evaluator_Rain_BelowThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 9.9m, 10m) };
        var evaluator = new WeatherConditionEvaluator(rainPrecipMm: 10.0m);
        var results = evaluator.Evaluate(days);
        Assert.DoesNotContain(results, r => r.Condition == "Rain");
    }

    [Fact]
    public void Evaluator_Rain_ExactThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 10.0m, 10m) };
        var evaluator = new WeatherConditionEvaluator(rainPrecipMm: 10.0m);
        var results = evaluator.Evaluate(days);
        Assert.Contains(results, r => r.Condition == "Rain");
    }

    [Fact]
    public void Evaluator_Rain_AboveThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 10.1m, 10m) };
        var evaluator = new WeatherConditionEvaluator(rainPrecipMm: 10.0m);
        var results = evaluator.Evaluate(days);
        Assert.Contains(results, r => r.Condition == "Rain");
    }

    [Fact]
    public void Evaluator_ProlongedRain_Consecutive3Days()
    {
        var days = new[]
        {
            new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 10.0m, 10m),
            new WeatherDayForecast(new DateTime(2026, 12, 2), 30m, 20m, 10.0m, 10m),
            new WeatherDayForecast(new DateTime(2026, 12, 3), 30m, 20m, 10.0m, 10m)
        };
        var evaluator = new WeatherConditionEvaluator(rainPrecipMm: 10.0m, prolongedRainDays: 3);
        var results = evaluator.Evaluate(days);
        Assert.Contains(results, r => r.Condition == "ProlongedRain");
        Assert.Equal(new DateTime(2026, 12, 1), results.First(r => r.Condition == "ProlongedRain").StartDate);
    }

    [Fact]
    public void Evaluator_ProlongedRain_BrokenStreak()
    {
        var days = new[]
        {
            new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 10.0m, 10m),
            new WeatherDayForecast(new DateTime(2026, 12, 2), 30m, 20m, 5.0m, 10m), // broken
            new WeatherDayForecast(new DateTime(2026, 12, 3), 30m, 20m, 10.0m, 10m),
            new WeatherDayForecast(new DateTime(2026, 12, 4), 30m, 20m, 10.0m, 10m)
        };
        var evaluator = new WeatherConditionEvaluator(rainPrecipMm: 10.0m, prolongedRainDays: 3);
        var results = evaluator.Evaluate(days);
        Assert.DoesNotContain(results, r => r.Condition == "ProlongedRain");
    }

    [Fact]
    public void Evaluator_Storm_ExactThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 30.0m, 60.0m) };
        var evaluator = new WeatherConditionEvaluator(stormGustKmh: 60.0m, stormPrecipMm: 30.0m);
        var results = evaluator.Evaluate(days);
        Assert.Contains(results, r => r.Condition == "Storm");
    }

    [Fact]
    public void Evaluator_Storm_BelowGust()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 30.0m, 59.9m) };
        var evaluator = new WeatherConditionEvaluator(stormGustKmh: 60.0m, stormPrecipMm: 30.0m);
        var results = evaluator.Evaluate(days);
        Assert.DoesNotContain(results, r => r.Condition == "Storm");
    }

    [Fact]
    public void Evaluator_Storm_BelowPrecip()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 30m, 20m, 29.9m, 60.0m) };
        var evaluator = new WeatherConditionEvaluator(stormGustKmh: 60.0m, stormPrecipMm: 30.0m);
        var results = evaluator.Evaluate(days);
        Assert.DoesNotContain(results, r => r.Condition == "Storm");
    }

    [Fact]
    public void Evaluator_Hot_ExactThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 35.0m, 20m, 0m, 10m) };
        var evaluator = new WeatherConditionEvaluator(hotTempMax: 35.0m);
        var results = evaluator.Evaluate(days);
        Assert.Contains(results, r => r.Condition == "Hot");
    }

    [Fact]
    public void Evaluator_Hot_BelowThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 34.9m, 20m, 0m, 10m) };
        var evaluator = new WeatherConditionEvaluator(hotTempMax: 35.0m);
        var results = evaluator.Evaluate(days);
        Assert.DoesNotContain(results, r => r.Condition == "Hot");
    }

    [Fact]
    public void Evaluator_Cold_ExactThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 25.0m, 15.0m, 0m, 10m) };
        var evaluator = new WeatherConditionEvaluator(coldTempMin: 15.0m);
        var results = evaluator.Evaluate(days);
        Assert.Contains(results, r => r.Condition == "Cold");
    }

    [Fact]
    public void Evaluator_Cold_AboveThreshold()
    {
        var days = new[] { new WeatherDayForecast(new DateTime(2026, 12, 1), 25.0m, 15.1m, 0m, 10m) };
        var evaluator = new WeatherConditionEvaluator(coldTempMin: 15.0m);
        var results = evaluator.Evaluate(days);
        Assert.DoesNotContain(results, r => r.Condition == "Cold");
    }
}

public class OpenMeteoWeatherProviderTests
{
    [Fact]
    public async Task Url_UsesInvariantCulture_UnderVietnameseCulture()
    {
        string? captured = null;
        var handler = new FakeHttpMessageHandler(req =>
        {
            captured = req.RequestUri!.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        });
        var httpClient = new HttpClient(handler);
        var factoryMock = new Moq.Mock<IHttpClientFactory>();
        factoryMock.Setup(f => f.CreateClient("OpenMeteo")).Returns(httpClient);
        var provider = new OpenMeteoWeatherProvider(factoryMock.Object, NullLogger<OpenMeteoWeatherProvider>.Instance);

        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("vi-VN");
            await provider.GetDailyForecastAsync(10.76, 106.66, 3);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = old;
        }

        Assert.NotNull(captured);
        Assert.Contains("latitude=10.76", captured);
        Assert.Contains("longitude=106.66", captured);
    }
    private class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(_handler(request));
    }

    [Fact]
    public async Task Provider_ValidResponse_ParsesSuccessfully()
    {
        var json = "{\"daily\":{\"time\":[\"2026-12-01\"],\"temperature_2m_max\":[36.5],\"temperature_2m_min\":[25.0],\"precipitation_sum\":[0.0],\"wind_gusts_10m_max\":[15.0]}}";
        var handler = new FakeHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        var httpClient = new HttpClient(handler);
        var factoryMock = new Moq.Mock<IHttpClientFactory>();
        factoryMock.Setup(f => f.CreateClient("OpenMeteo")).Returns(httpClient);

        var provider = new OpenMeteoWeatherProvider(factoryMock.Object, NullLogger<OpenMeteoWeatherProvider>.Instance);
        var result = await provider.GetDailyForecastAsync(10.76, 106.66, 3);

        Assert.Single(result);
        Assert.Equal(36.5m, result[0].TempMax);
    }

    [Fact]
    public async Task Provider_Timeout_ReturnsEmpty()
    {
        var handler = new FakeHttpMessageHandler(req => throw new TaskCanceledException());
        var httpClient = new HttpClient(handler);
        var factoryMock = new Moq.Mock<IHttpClientFactory>();
        factoryMock.Setup(f => f.CreateClient("OpenMeteo")).Returns(httpClient);

        var provider = new OpenMeteoWeatherProvider(factoryMock.Object, NullLogger<OpenMeteoWeatherProvider>.Instance);
        var result = await provider.GetDailyForecastAsync(10.76, 106.66, 3);

        Assert.Empty(result);
    }

    [Fact]
    public async Task Provider_Http500_ReturnsEmpty()
    {
        var handler = new FakeHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var httpClient = new HttpClient(handler);
        var factoryMock = new Moq.Mock<IHttpClientFactory>();
        factoryMock.Setup(f => f.CreateClient("OpenMeteo")).Returns(httpClient);

        var provider = new OpenMeteoWeatherProvider(factoryMock.Object, NullLogger<OpenMeteoWeatherProvider>.Instance);
        var result = await provider.GetDailyForecastAsync(10.76, 106.66, 3);

        Assert.Empty(result);
    }

    [Fact]
    public async Task Provider_MalformedJson_ReturnsEmpty()
    {
        var handler = new FakeHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("INVALID_JSON") });
        var httpClient = new HttpClient(handler);
        var factoryMock = new Moq.Mock<IHttpClientFactory>();
        factoryMock.Setup(f => f.CreateClient("OpenMeteo")).Returns(httpClient);

        var provider = new OpenMeteoWeatherProvider(factoryMock.Object, NullLogger<OpenMeteoWeatherProvider>.Instance);
        var result = await provider.GetDailyForecastAsync(10.76, 106.66, 3);

        Assert.Empty(result);
    }
}

public class WeatherRestockIntegrationTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public WeatherRestockIntegrationTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Restock_28DayWindow_BoundaryCheck()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var setting = await db.StoreSettings.FirstOrDefaultAsync(s => s.Id == 1) ?? db.StoreSettings.Add(new StoreSetting { Id = 1, StoreName = "Test" }).Entity;
        double? oldLat = setting.Latitude;
        double? oldLon = setting.Longitude;
        setting.Latitude = 10.76;
        setting.Longitude = 106.66;
        await db.SaveChangesAsync();

        int? userId = null;
        int? prodId = null;
        var orderCodes = new List<string> { "INV-BND-10", "INV-BND-35", "INV-CANC", "INV-HELD", "INV-PEND", "INV-RET" };

        try
        {
            var user = new User
            {
                Username = "bnd_user_" + Guid.NewGuid().ToString("N").Substring(0, 6),
                FullName = "Boundary User",
                Email = "bnd_" + Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
                PasswordHash = Hashing.Hash("password123"),
                Role = UserRole.Manager
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            userId = user.Id;

            var cat = await db.Categories.FirstAsync(c => c.Name == "Nước giải khát");
            var prod = new Product
            {
                Name = "Bnd Product " + Guid.NewGuid().ToString("N").Substring(0, 6),
                CategoryId = cat.Id,
                Barcode = "988" + Random.Shared.Next(100000, 999999),
                CostPrice = 10000m,
                RetailPrice = 20000m,
                CurrentStock = 0m,
                IsActive = true
            };
            db.Products.Add(prod);
            await db.SaveChangesAsync();
            prodId = prod.Id;

            var o10 = new Order
            {
                Code = "INV-BND-10",
                CashierId = userId.Value,
                Subtotal = 200000m, Total = 200000m, PaidAmount = 200000m,
                Status = OrderStatus.Completed,
                CreatedAt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(-10), DateTimeKind.Utc)
            };
            db.Orders.Add(o10);
            await db.SaveChangesAsync();

            var item10 = new OrderItem
            {
                OrderId = o10.Id,
                ProductId = prodId.Value,
                Qty = 10m,
                UnitPrice = 20000m,
                Total = 200000m,
                Cancelled = false
            };
            db.OrderItems.Add(item10);

            var o35 = new Order
            {
                Code = "INV-BND-35",
                CashierId = userId.Value,
                Subtotal = 2000000m, Total = 2000000m, PaidAmount = 2000000m,
                Status = OrderStatus.Completed,
                CreatedAt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(-35), DateTimeKind.Utc)
            };
            db.Orders.Add(o35);
            await db.SaveChangesAsync();

            var item35 = new OrderItem
            {
                OrderId = o35.Id,
                ProductId = prodId.Value,
                Qty = 100m,
                UnitPrice = 20000m,
                Total = 2000000m,
                Cancelled = false
            };
            db.OrderItems.Add(item35);
            await db.SaveChangesAsync();

            var mockWeather = new MockWeatherProvider(new[]
            {
                new WeatherDayForecast(DateTime.UtcNow.Date, 36.0m, 25.0m, 0m, 10m),
                new WeatherDayForecast(DateTime.UtcNow.Date.AddDays(1), 36.0m, 25.0m, 0m, 10m),
                new WeatherDayForecast(DateTime.UtcNow.Date.AddDays(2), 36.0m, 25.0m, 0m, 10m)
            });

            var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            var logger = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WeatherRestockService>>();

            var restockService = new WeatherRestockService(db, mockWeather, config, logger);
            var insights = await restockService.GetWeatherInsightsAsync(3);

            var rec = insights.Recommendations.FirstOrDefault(r => r.ProductId == prodId.Value);
            if (rec == null) throw new InvalidOperationException($"Recommendations count: {insights.Recommendations.Count}, Conditions count: {insights.Conditions.Count}");
            Assert.Equal(2m, rec.SuggestedQty);
            Assert.Equal(1.30m, rec.Coefficient);
        }
        finally
        {
            try
            {
                var cleanupDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var ordersToRemove = await cleanupDb.Orders.Where(o => orderCodes.Contains(o.Code)).ToListAsync();
                cleanupDb.OrderItems.RemoveRange(ordersToRemove.SelectMany(o => o.Items));
                cleanupDb.Orders.RemoveRange(ordersToRemove);

                if (prodId.HasValue)
                {
                    var p = await cleanupDb.Products.FindAsync(prodId.Value);
                    if (p != null) cleanupDb.Products.Remove(p);
                }

                if (userId.HasValue)
                {
                    var u = await cleanupDb.Users.FindAsync(userId.Value);
                    if (u != null) cleanupDb.Users.Remove(u);
                }

                var set = await cleanupDb.StoreSettings.FirstAsync(s => s.Id == 1);
                set.Latitude = oldLat;
                set.Longitude = oldLon;

                await cleanupDb.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Cleanup error: {ex.Message}");
            }
        }
    }

    [Fact]
    public async Task Config_CategoryFactors_MustExistInSeededCategories()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        var dbCategories = await db.Categories.Select(c => c.Name).ToListAsync();
        var cfSection = config.GetSection("Weather:CategoryFactors");
        var configuredCategories = cfSection.GetChildren().Select(c => c.Key).ToList();

        foreach (var cfgCat in configuredCategories)
        {
            Assert.Contains(cfgCat, dbCategories);
        }
    }
}

public class WeatherEndpointsTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public WeatherEndpointsTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    private string GenerateToken(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User
        {
            Id = 999,
            Username = role == UserRole.Manager ? "mgr_weather" : "cashier_weather",
            FullName = "Test User",
            Role = role
        };
        return ticketService.IssueAccessToken(user);
    }

    private HttpClient CreateClientWithRole(UserRole role)
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Location_OutsideVietnamBounds_Returns400()
    {
        var client = CreateClientWithRole(UserRole.Manager);
        var response = await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 50.0,
            longitude = 106.0,
            province = "Hà Nội",
            locationSource = "gps"
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Location_SingleCoordinateMissing_Returns400()
    {
        var client = CreateClientWithRole(UserRole.Manager);
        var response = await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 10.76,
            longitude = (double?)null,
            province = "TP.HCM",
            locationSource = "gps"
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Location_InvalidLocationSource_Returns400()
    {
        var client = CreateClientWithRole(UserRole.Manager);
        var response = await client.PutAsJsonAsync("/api/v1/settings/location", new
        {
            latitude = 10.76,
            longitude = 106.66,
            province = "TP.HCM",
            locationSource = "invalid_source"
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Location_CashierRole_Returns403()
    {
        var client = CreateClientWithRole(UserRole.Cashier);
        var response = await client.GetAsync("/api/v1/settings/location");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Location_AccountantRole_Returns403()
    {
        var client = CreateClientWithRole(UserRole.Accountant);
        var response = await client.GetAsync("/api/v1/settings/location");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetWeatherInsights_Cashier_Forbidden()
    {
        var client = CreateClientWithRole(UserRole.Cashier);
        var response = await client.GetAsync("/api/v1/restock/weather-insights?days=3");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
