using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class WeatherFoundationTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public WeatherFoundationTests(TestAppFactory factory) => _factory = factory;

    private class FakeTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;
        public FakeTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    [Fact]
    public async Task MockWeatherProvider_TimeProvider_ShiftsToVietnamDate()
    {
        // 2026-12-10 18:30 UTC => +7 hours = 2026-12-11 01:30 VN time
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 18, 30, 0, TimeSpan.Zero));
        var provider = new MockWeatherProvider(config: null, timeProvider: fakeTime);
        var forecast = await provider.GetDailyForecastAsync(10.76, 106.66, 3);

        Assert.Equal(new DateTime(2026, 12, 11), forecast[0].Date);
    }

    [Fact]
    public async Task OpenMeteoUrl_ContainsTimezoneAndInvariantCulture()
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
        Assert.Contains("timezone=Asia/Ho_Chi_Minh", captured);
        Assert.Contains("latitude=10.76", captured);
        Assert.Contains("longitude=106.66", captured);
    }

    [Fact]
    public async Task WeatherRestockService_ReturnsLocationMissing_WhenCoordsNull()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            double? oldLat = setting.Latitude;
            double? oldLon = setting.Longitude;
            setting.Latitude = null;
            setting.Longitude = null;
            await db.SaveChangesAsync();

            var mockWeather = new MockWeatherProvider();
            var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            var logger = NullLogger<WeatherRestockService>.Instance;

            var service = new WeatherRestockService(db, mockWeather, config, logger);
            var result = await service.GetWeatherInsightsAsync(3);

            Assert.True(result.LocationMissing);
            Assert.False(result.WeatherAvailable);

            setting.Latitude = oldLat;
            setting.Longitude = oldLon;
            await db.SaveChangesAsync();
        });
    }

    [Theory]
    [InlineData("Rain", "Rain")]
    [InlineData("Heat", "Hot")]
    [InlineData("Storm", "Storm")]
    [InlineData("Normal", "")]
    [InlineData("InvalidScenario", "")] // Fallback to default
    public async Task MockWeatherProvider_CustomThresholds_TriggersCorrectly(string scenario, string expectedCondition)
    {
        var inMemory = new Dictionary<string, string?>
        {
            ["Weather:MockScenario"] = scenario,
            ["Weather:Thresholds:RainPrecipMm"] = "40.0",
            ["Weather:Thresholds:HotTempMax"] = "45.0",
            ["Weather:Thresholds:StormGustKmh"] = "100.0",
            ["Weather:Thresholds:StormPrecipMm"] = "80.0",
            ["Weather:Thresholds:ProlongedRainDays"] = "3"
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(inMemory).Build();

        var provider = new MockWeatherProvider(config);
        var forecast = await provider.GetDailyForecastAsync(10.76, 106.66, 3);
        var evaluator = new WeatherConditionEvaluator(
            rainPrecipMm: 40.0m,
            stormGustKmh: 100.0m,
            stormPrecipMm: 80.0m,
            hotTempMax: 45.0m
        );
        var results = evaluator.Evaluate(forecast);

        if (string.IsNullOrEmpty(expectedCondition))
        {
            if (scenario == "InvalidScenario")
            {
                Assert.NotEmpty(forecast);
            }
            else
            {
                Assert.DoesNotContain(results, r => r.Condition == "Rain" || r.Condition == "Hot" || r.Condition == "Storm");
            }
        }
        else
        {
            Assert.Contains(results, r => r.Condition == expectedCondition);
        }
    }

    [Fact]
    public async Task MockWeatherProvider_MixedScenario_CustomThresholds_HasRainHotStorm()
    {
        var inMemory = new Dictionary<string, string?>
        {
            ["Weather:MockScenario"] = "Mixed",
            ["Weather:Thresholds:RainPrecipMm"] = "40.0",
            ["Weather:Thresholds:HotTempMax"] = "45.0",
            ["Weather:Thresholds:StormGustKmh"] = "100.0",
            ["Weather:Thresholds:StormPrecipMm"] = "80.0",
            ["Weather:Thresholds:ProlongedRainDays"] = "3"
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(inMemory).Build();

        var provider = new MockWeatherProvider(config);
        var forecast = await provider.GetDailyForecastAsync(10.76, 106.66, 3);
        var evaluator = new WeatherConditionEvaluator(
            rainPrecipMm: 40.0m,
            stormGustKmh: 100.0m,
            stormPrecipMm: 80.0m,
            hotTempMax: 45.0m
        );
        var results = evaluator.Evaluate(forecast);

        Assert.Contains(results, r => r.Condition == "Rain");
        Assert.Contains(results, r => r.Condition == "Hot");
        Assert.Contains(results, r => r.Condition == "Storm");
    }

    [Fact]
    public async Task MockWeatherProvider_DI_ActivatorUtilities_WorksWithoutAmbiguity()
    {
        var inMemory = new Dictionary<string, string?>
        {
            ["Weather:MockScenario"] = "Heat",
            ["Weather:Thresholds:HotTempMax"] = "35.0"
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(inMemory).Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        var provider = services.BuildServiceProvider();

        var mockProvider = ActivatorUtilities.CreateInstance<MockWeatherProvider>(provider);
        var forecast = await mockProvider.GetDailyForecastAsync(10.76, 106.66, 3);
        var evaluator = new WeatherConditionEvaluator(hotTempMax: 35.0m);
        var results = evaluator.Evaluate(forecast);

        Assert.Contains(results, r => r.Condition == "Hot");
    }

    [Fact]
    public async Task Cache_TomorrowStart_CallsProvider()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 18, 30, 0, TimeSpan.Zero));
            var tomorrow = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 3; i++)
            {
                db.WeatherDailies.Add(new WeatherDaily
                {
                    Date = tomorrow.AddDays(i),
                    Kind = "Forecast",
                    TempMax = 35m,
                    TempMin = 25m,
                    PrecipSum = 0m,
                    GustMax = 10m,
                    Source = "TestCacheTomorrow",
                    FetchedAt = fakeTime.GetUtcNow().UtcDateTime
                });
            }
            await db.SaveChangesAsync();

            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var callCount = 0;
            var mockWeather = new TrackingWeatherProvider(days =>
            {
                callCount++;
                return Enumerable.Range(0, days)
                    .Select(i => new WeatherDayForecast(new DateTime(2026, 12, 11).AddDays(i), 35m, 25m, 0m, 10m))
                    .ToList();
            });

            var inMemory = new Dictionary<string, string?>
            {
                ["Weather:Provider"] = "TestCacheTomorrow"
            };
            var config = new ConfigurationBuilder()
                .AddConfiguration(scope.ServiceProvider.GetRequiredService<IConfiguration>())
                .AddInMemoryCollection(inMemory)
                .Build();

            var service = new WeatherRestockService(db, mockWeather, config, NullLogger<WeatherRestockService>.Instance, null, fakeTime);

            await service.GetWeatherInsightsAsync(3);
            Assert.Equal(1, callCount);
        });
    }

    [Fact]
    public async Task Cache_TodayStartFresh_DoesNotCallProvider()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 18, 30, 0, TimeSpan.Zero));
            var todayVn = new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 3; i++)
            {
                db.WeatherDailies.Add(new WeatherDaily
                {
                    Date = todayVn.AddDays(i),
                    Kind = "Forecast",
                    TempMax = 35m,
                    TempMin = 25m,
                    PrecipSum = 0m,
                    GustMax = 10m,
                    Source = "TestCacheToday",
                    FetchedAt = fakeTime.GetUtcNow().UtcDateTime
                });
            }
            await db.SaveChangesAsync();

            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var callCount = 0;
            var mockWeather = new TrackingWeatherProvider(days =>
            {
                callCount++;
                return Enumerable.Range(0, days)
                    .Select(i => new WeatherDayForecast(todayVn.AddDays(i), 35m, 25m, 0m, 10m))
                    .ToList();
            });

            var inMemory = new Dictionary<string, string?>
            {
                ["Weather:Provider"] = "TestCacheToday"
            };
            var config = new ConfigurationBuilder()
                .AddConfiguration(scope.ServiceProvider.GetRequiredService<IConfiguration>())
                .AddInMemoryCollection(inMemory)
                .Build();

            var service = new WeatherRestockService(db, mockWeather, config, NullLogger<WeatherRestockService>.Instance, null, fakeTime);

            await service.GetWeatherInsightsAsync(3);
            Assert.Equal(0, callCount);
        });
    }

    private class TrackingWeatherProvider : IWeatherProvider
    {
        private readonly Func<int, IReadOnlyList<WeatherDayForecast>> _func;
        public TrackingWeatherProvider(Func<int, IReadOnlyList<WeatherDayForecast>> func) => _func = func;
        public Task<IReadOnlyList<WeatherDayForecast>> GetDailyForecastAsync(double lat, double lon, int days, CancellationToken ct = default)
            => Task.FromResult(_func(days));
    }

    private class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(_handler(request));
    }
}
