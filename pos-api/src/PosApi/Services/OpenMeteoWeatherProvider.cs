using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace PosApi.Services;

public class OpenMeteoWeatherProvider : IWeatherProvider
{
    private readonly HttpClient _client;
    private readonly ILogger<OpenMeteoWeatherProvider> _logger;

    public OpenMeteoWeatherProvider(IHttpClientFactory httpClientFactory, ILogger<OpenMeteoWeatherProvider> logger)
    {
        _client = httpClientFactory.CreateClient("OpenMeteo");
        if (_client.Timeout == TimeSpan.Zero || _client.Timeout > TimeSpan.FromSeconds(3))
        {
            _client.Timeout = TimeSpan.FromSeconds(3);
        }
        _logger = logger;
    }

    public async Task<IReadOnlyList<WeatherDayForecast>> GetDailyForecastAsync(double lat, double lon, int days, CancellationToken ct = default)
    {
        try
        {
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}&longitude={lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}&daily=temperature_2m_max,temperature_2m_min,precipitation_sum,wind_gusts_10m_max&timezone=Asia/Ho_Chi_Minh&forecast_days={days}";
            var response = await _client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("OpenMeteo API returned non-success status: {StatusCode}", response.StatusCode);
                return Array.Empty<WeatherDayForecast>();
            }

            var data = await response.Content.ReadFromJsonAsync<OpenMeteoResponse>(cancellationToken: ct);
            if (data?.Daily == null || data.Daily.Time == null)
            {
                return Array.Empty<WeatherDayForecast>();
            }

            var list = new List<WeatherDayForecast>();
            for (int i = 0; i < data.Daily.Time.Count; i++)
            {
                if (DateTime.TryParse(data.Daily.Time[i], out var dt))
                {
                    var maxT = i < data.Daily.Temperature2mMax.Count ? (decimal)data.Daily.Temperature2mMax[i] : 0m;
                    var minT = i < data.Daily.Temperature2mMin.Count ? (decimal)data.Daily.Temperature2mMin[i] : 0m;
                    var precip = i < data.Daily.PrecipitationSum.Count ? (decimal)data.Daily.PrecipitationSum[i] : 0m;
                    var gust = i < data.Daily.WindGusts10mMax.Count ? (decimal)data.Daily.WindGusts10mMax[i] : 0m;

                    list.Add(new WeatherDayForecast(dt.Date, maxT, minT, precip, gust));
                }
            }
            return list;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to fetch forecast from OpenMeteo");
            return Array.Empty<WeatherDayForecast>();
        }
    }
}

public class OpenMeteoResponse
{
    [JsonPropertyName("daily")]
    public OpenMeteoDaily? Daily { get; set; }
}

public class OpenMeteoDaily
{
    [JsonPropertyName("time")]
    public List<string> Time { get; set; } = new();

    [JsonPropertyName("temperature_2m_max")]
    public List<double> Temperature2mMax { get; set; } = new();

    [JsonPropertyName("temperature_2m_min")]
    public List<double> Temperature2mMin { get; set; } = new();

    [JsonPropertyName("precipitation_sum")]
    public List<double> PrecipitationSum { get; set; } = new();

    [JsonPropertyName("wind_gusts_10m_max")]
    public List<double> WindGusts10mMax { get; set; } = new();
}
