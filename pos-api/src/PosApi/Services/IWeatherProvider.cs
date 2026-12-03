namespace PosApi.Services;

public record WeatherDayForecast(DateTime Date, decimal TempMax, decimal TempMin, decimal PrecipSum, decimal GustMax);

public interface IWeatherProvider
{
    Task<IReadOnlyList<WeatherDayForecast>> GetDailyForecastAsync(double lat, double lon, int days, CancellationToken ct = default);
}
