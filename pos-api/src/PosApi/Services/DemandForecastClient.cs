using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PosApi.Services;

public record ProductDemandInput(int ProductId, string Category, IReadOnlyDictionary<DateTime, decimal> DailySales);

public interface IDemandForecastClient
{
    /// <summary>Tong nhu cau du bao theo san pham. Tra null neu ai-service khong dung duoc.</summary>
    Task<IReadOnlyDictionary<int, decimal>?> ForecastTotalsAsync(
        IReadOnlyList<WeatherDayForecast> days,
        IReadOnlyList<ProductDemandInput> products,
        CancellationToken ct = default);
}

public class DemandForecastClient : IDemandForecastClient
{
    public const string HttpClientName = "AiForecastClient";
    private readonly IHttpClientFactory _factory;
    private readonly IConfiguration _config;
    private readonly ILogger<DemandForecastClient> _logger;

    public DemandForecastClient(IHttpClientFactory factory, IConfiguration config, ILogger<DemandForecastClient> logger)
    {
        _factory = factory;
        _config = config;
        _logger = logger;
    }

    private sealed class ForecastItem { public int ProductId { get; set; } public decimal Total { get; set; } }
    private sealed class ForecastResponse { public List<ForecastItem> Forecasts { get; set; } = new(); }

    public async Task<IReadOnlyDictionary<int, decimal>?> ForecastTotalsAsync(
        IReadOnlyList<WeatherDayForecast> days,
        IReadOnlyList<ProductDemandInput> products,
        CancellationToken ct = default)
    {
        var baseUrl = _config["AiService:BaseUrl"];
        var token = _config["AiService:InternalToken"];
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(token) || days.Count == 0 || products.Count == 0)
            return null;

        string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            var payload = new
            {
                days = days.Select(d => new
                {
                    date = D(d.Date),
                    tmax = Convert.ToDouble(d.TempMax, CultureInfo.InvariantCulture),
                    tmin = Convert.ToDouble(d.TempMin, CultureInfo.InvariantCulture),
                    precip = Convert.ToDouble(d.PrecipSum, CultureInfo.InvariantCulture),
                    gust = Convert.ToDouble(d.GustMax, CultureInfo.InvariantCulture)
                }),
                products = products.Select(p => new
                {
                    productId = p.ProductId,
                    category = p.Category,
                    sales = p.DailySales.Select(kv => new { date = D(kv.Key), qty = kv.Value })
                })
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/v1/ai/forecast/demand")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var http = _factory.CreateClient(HttpClientName);
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("ai-service forecast tra {Status}, quay ve cong thuc he so", (int)resp.StatusCode);
                return null;
            }
            var dto = await resp.Content.ReadFromJsonAsync<ForecastResponse>(cancellationToken: ct);
            if (dto == null) return null;
            return dto.Forecasts.ToDictionary(f => f.ProductId, f => f.Total);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Khong goi duoc ai-service forecast, quay ve cong thuc he so");
            return null;
        }
    }
}