using Microsoft.Extensions.Configuration;

namespace PosApi.Services;

public class MockWeatherProvider : IWeatherProvider
{
    private readonly IReadOnlyList<WeatherDayForecast> _mockData;

    public MockWeatherProvider(IReadOnlyList<WeatherDayForecast> mockData)
    {
        _mockData = mockData;
    }

    public MockWeatherProvider(IConfiguration? config = null, TimeProvider? timeProvider = null)
    {
        timeProvider ??= TimeProvider.System;
        var vnNow = timeProvider.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime;
        var today = vnNow.Date;

        string scenario = config?["Weather:MockScenario"] ?? "Default";

        var tSection = config?.GetSection("Weather:Thresholds");
        decimal rainPrecip = tSection?.GetValue<decimal>("RainPrecipMm") ?? 10.0m;
        int prolongedRainDays = tSection?.GetValue<int>("ProlongedRainDays") ?? 3;
        decimal stormGust = tSection?.GetValue<decimal>("StormGustKmh") ?? 60.0m;
        decimal stormPrecip = tSection?.GetValue<decimal>("StormPrecipMm") ?? 30.0m;
        decimal hotTemp = tSection?.GetValue<decimal>("HotTempMax") ?? 35.0m;
        decimal coldTemp = tSection?.GetValue<decimal>("ColdTempMin") ?? 15.0m;

        int numDays = Math.Max(3, prolongedRainDays);
        var list = new List<WeatherDayForecast>();

        switch (scenario.ToLowerInvariant())
        {
            case "rain":
                for (int i = 0; i < numDays; i++)
                {
                    list.Add(new WeatherDayForecast(today.AddDays(i), hotTemp - 5m, coldTemp + 5m, rainPrecip * 1.5m, 15.0m));
                }
                break;
            case "heat":
                for (int i = 0; i < numDays; i++)
                {
                    list.Add(new WeatherDayForecast(today.AddDays(i), hotTemp + 2.0m, coldTemp + 5m, 0m, 10m));
                }
                break;
            case "storm":
                for (int i = 0; i < numDays; i++)
                {
                    list.Add(new WeatherDayForecast(today.AddDays(i), 25.0m, 20.0m, stormPrecip + 5.0m, stormGust + 10.0m));
                }
                break;
            case "normal":
                for (int i = 0; i < numDays; i++)
                {
                    list.Add(new WeatherDayForecast(today.AddDays(i), hotTemp - 5m, coldTemp + 5m, 0m, 10m));
                }
                break;
            case "mixed":
                for (int i = 0; i < numDays; i++)
                {
                    if (i % 3 == 0)
                        list.Add(new WeatherDayForecast(today.AddDays(i), hotTemp - 5m, coldTemp + 5m, rainPrecip * 1.5m, 15.0m)); // Rain
                    else if (i % 3 == 1)
                        list.Add(new WeatherDayForecast(today.AddDays(i), hotTemp + 2.0m, coldTemp + 5m, 0m, 10m)); // Heat
                    else
                        list.Add(new WeatherDayForecast(today.AddDays(i), 25.0m, 20.0m, stormPrecip + 5.0m, stormGust + 10.0m)); // Storm
                }
                break;
            default:
                for (int i = 0; i < numDays; i++)
                {
                    list.Add(new WeatherDayForecast(today.AddDays(i), hotTemp + 1.5m, coldTemp + 5m, 0m, 15.0m));
                }
                break;
        }

        _mockData = list;
    }

    public Task<IReadOnlyList<WeatherDayForecast>> GetDailyForecastAsync(double lat, double lon, int days, CancellationToken ct = default)
    {
        return Task.FromResult<IReadOnlyList<WeatherDayForecast>>(_mockData.Take(days).ToList());
    }
}
