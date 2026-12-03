namespace PosApi.Services;

public class MockWeatherProvider : IWeatherProvider
{
    private readonly IReadOnlyList<WeatherDayForecast> _mockData;

    public MockWeatherProvider(IReadOnlyList<WeatherDayForecast>? mockData = null)
    {
        _mockData = mockData ?? new List<WeatherDayForecast>
        {
            new WeatherDayForecast(DateTime.UtcNow.Date, 36.5m, 26.0m, 0m, 15m),
            new WeatherDayForecast(DateTime.UtcNow.Date.AddDays(1), 37.0m, 27.0m, 12m, 20m),
            new WeatherDayForecast(DateTime.UtcNow.Date.AddDays(2), 34.0m, 25.0m, 35m, 65m)
        };
    }

    public Task<IReadOnlyList<WeatherDayForecast>> GetDailyForecastAsync(double lat, double lon, int days, CancellationToken ct = default)
    {
        return Task.FromResult<IReadOnlyList<WeatherDayForecast>>(_mockData.Take(days).ToList());
    }
}
