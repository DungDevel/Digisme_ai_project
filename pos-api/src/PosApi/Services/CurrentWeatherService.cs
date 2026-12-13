using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace PosApi.Services;

public class StoreLocationDto
{
    public string? Address { get; set; }
    public string? Province { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

public class CurrentWeatherDto
{
    public decimal Temperature { get; set; }
    public decimal Humidity { get; set; }
    public string Description { get; set; } = string.Empty;
    public string ObservedAt { get; set; } = string.Empty;
}

public class DailyForecastDto
{
    public string Date { get; set; } = string.Empty;
    public decimal TempMin { get; set; }
    public decimal TempMax { get; set; }
    public decimal RainMm { get; set; }
    public decimal? RainChance { get; set; }
    public string? Description { get; set; }
}

public record LiveWeather(CurrentWeatherDto Current, List<DailyForecastDto> Forecast);

public interface ICurrentWeatherService
{
    Task<LiveWeather?> GetAsync(double lat, double lon, int days);
}

public class CurrentWeatherService : ICurrentWeatherService
{
    private readonly IHttpClientFactory _factory;
    private readonly ILogger<CurrentWeatherService> _logger;

    public CurrentWeatherService(IHttpClientFactory factory, ILogger<CurrentWeatherService> logger)
    {
        _factory = factory;
        _logger = logger;
    }

    public async Task<LiveWeather?> GetAsync(double lat, double lon, int days)
    {
        try
        {
            var client = _factory.CreateClient("OpenMeteo");
            client.Timeout = TimeSpan.FromSeconds(3);

            var url = "https://api.open-meteo.com/v1/forecast"
                + $"?latitude={lat.ToString(CultureInfo.InvariantCulture)}"
                + $"&longitude={lon.ToString(CultureInfo.InvariantCulture)}"
                + "&current=temperature_2m,relative_humidity_2m,weather_code"
                + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_sum,precipitation_probability_max"
                + $"&timezone=Asia/Ho_Chi_Minh&forecast_days={days}";

            var data = await client.GetFromJsonAsync<LiveResponse>(url);
            if (data?.Current == null || data.Daily == null) return null;

            var current = new CurrentWeatherDto
            {
                Temperature = data.Current.Temperature ?? 0m,
                Humidity = data.Current.Humidity ?? 0m,
                Description = Describe(data.Current.WeatherCode),
                ObservedAt = data.Current.Time
            };

            var d = data.Daily;
            var forecast = d.Time.Select((date, i) => new DailyForecastDto
            {
                Date = date,
                TempMin = d.TempMin.ElementAtOrDefault(i) ?? 0m,
                TempMax = d.TempMax.ElementAtOrDefault(i) ?? 0m,
                RainMm = d.Rain.ElementAtOrDefault(i) ?? 0m,
                RainChance = d.RainChance.ElementAtOrDefault(i),
                Description = Describe(d.WeatherCode.ElementAtOrDefault(i))
            }).ToList();

            return new LiveWeather(current, forecast);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không lấy được thời tiết hiện tại từ Open-Meteo");
            return null;
        }
    }

    // Mã thời tiết WMO mà Open-Meteo trả về
    private static string Describe(int? code) => code switch
    {
        0 => "Trời quang",
        1 => "Ít mây",
        2 => "Mây rải rác",
        3 => "Nhiều mây",
        45 or 48 => "Sương mù",
        >= 51 and <= 57 => "Mưa phùn",
        61 or 80 => "Mưa nhẹ",
        63 or 81 => "Mưa vừa",
        65 or 82 => "Mưa to",
        66 or 67 => "Mưa lạnh",
        >= 71 and <= 77 => "Có tuyết",
        85 or 86 => "Mưa tuyết",
        >= 95 => "Dông",
        _ => "Không rõ"
    };

    private class LiveResponse
    {
        [JsonPropertyName("current")] public LiveCurrent? Current { get; set; }
        [JsonPropertyName("daily")] public LiveDaily? Daily { get; set; }
    }

    private class LiveCurrent
    {
        [JsonPropertyName("time")] public string Time { get; set; } = string.Empty;
        [JsonPropertyName("temperature_2m")] public decimal? Temperature { get; set; }
        [JsonPropertyName("relative_humidity_2m")] public decimal? Humidity { get; set; }
        [JsonPropertyName("weather_code")] public int? WeatherCode { get; set; }
    }

    private class LiveDaily
    {
        [JsonPropertyName("time")] public List<string> Time { get; set; } = new();
        [JsonPropertyName("weather_code")] public List<int?> WeatherCode { get; set; } = new();
        [JsonPropertyName("temperature_2m_max")] public List<decimal?> TempMax { get; set; } = new();
        [JsonPropertyName("temperature_2m_min")] public List<decimal?> TempMin { get; set; } = new();
        [JsonPropertyName("precipitation_sum")] public List<decimal?> Rain { get; set; } = new();
        [JsonPropertyName("precipitation_probability_max")] public List<decimal?> RainChance { get; set; } = new();
    }
}
