using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PosApi.Data;
using PosApi.Domain;

namespace PosApi.Services;

public class WeatherInsightResponseDto
{
    public bool LocationMissing { get; set; }
    public bool WeatherAvailable { get; set; } = true;
    public bool IsStale { get; set; }
    public string Source { get; set; } = "Open-Meteo";
    public string Attribution { get; set; } = "Weather data by Open-Meteo.com (CC BY 4.0)";
    public string Disclaimer { get; set; } = "ước lượng từ dữ liệu, không phải cảnh báo chính thức";
    public List<WeatherConditionDto> Conditions { get; set; } = new();
    public List<RestockRecommendationDto> Recommendations { get; set; } = new();
}

public class WeatherConditionDto
{
    public string Condition { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public class RestockRecommendationDto
{
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public decimal Coefficient { get; set; }
    public string Reason { get; set; } = string.Empty;
    public decimal SuggestedQty { get; set; }
    public decimal CurrentStock { get; set; }
}

public interface IWeatherRestockService
{
    Task<WeatherInsightResponseDto> GetWeatherInsightsAsync(int days);
}

public class WeatherRestockService : IWeatherRestockService
{
    private readonly AppDbContext _db;
    private readonly IWeatherProvider _weatherProvider;
    private readonly IConfiguration _config;
    private readonly ILogger<WeatherRestockService> _logger;
    private readonly IDemandForecastClient? _forecastClient;

    public WeatherRestockService(
        AppDbContext db,
        IWeatherProvider weatherProvider,
        IConfiguration config,
        ILogger<WeatherRestockService> logger,
        IDemandForecastClient? forecastClient = null)
    {
        _db = db;
        _weatherProvider = weatherProvider;
        _config = config;
        _logger = logger;
        _forecastClient = forecastClient;
    }

    public async Task<WeatherInsightResponseDto> GetWeatherInsightsAsync(int days)
    {
        var setting = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null || !setting.Latitude.HasValue || !setting.Longitude.HasValue)
        {
            return new WeatherInsightResponseDto
            {
                LocationMissing = true,
                WeatherAvailable = false
            };
        }

        double lat = setting.Latitude.Value;
        double lon = setting.Longitude.Value;
        string sourceName = _config["Weather:Provider"] ?? "OpenMeteo";

        // Check cache in WeatherDailies
        var today = DateTime.UtcNow.Date;
        var cachedRecords = await _db.WeatherDailies
            .Where(w => w.Source == sourceName && w.Date >= today)
            .OrderBy(w => w.Date)
            .ToListAsync();

        bool needsFetch = true;
        bool isStale = false;
        IReadOnlyList<WeatherDayForecast> forecasts = new List<WeatherDayForecast>();

        if (cachedRecords.Count > 0)
        {
            var latestFetchedAt = cachedRecords.Max(w => w.FetchedAt);
            if (DateTime.UtcNow - latestFetchedAt <= TimeSpan.FromHours(6))
            {
                needsFetch = false;
                forecasts = cachedRecords.Select(w => new WeatherDayForecast(w.Date, w.TempMax, w.TempMin, w.PrecipSum, w.GustMax)).ToList();
            }
        }

        if (needsFetch)
        {
            try
            {
                var fresh = await _weatherProvider.GetDailyForecastAsync(lat, lon, Math.Max(days, 3));
                if (fresh != null && fresh.Count > 0)
                {
                    forecasts = fresh;
                    // Upsert into WeatherDailies
                    foreach (var f in fresh)
                    {
                        var fDateUtc = DateTime.SpecifyKind(f.Date.Date, DateTimeKind.Utc);
                        var existing = await _db.WeatherDailies.FirstOrDefaultAsync(w => w.Source == sourceName && w.Date == fDateUtc && w.Kind == "Forecast");
                        if (existing != null)
                        {
                            existing.TempMax = f.TempMax;
                            existing.TempMin = f.TempMin;
                            existing.PrecipSum = f.PrecipSum;
                            existing.GustMax = f.GustMax;
                            existing.FetchedAt = DateTime.UtcNow;
                        }
                        else
                        {
                            var tracked = _db.WeatherDailies.Local
                                .FirstOrDefault(w => w.Source == sourceName && w.Date == fDateUtc && w.Kind == "Forecast");
                            if (tracked == null)
                            {
                                _db.WeatherDailies.Add(new WeatherDaily
                                {
                                    Date = fDateUtc,
                                    Kind = "Forecast",
                                    TempMax = f.TempMax,
                                    TempMin = f.TempMin,
                                    PrecipSum = f.PrecipSum,
                                    GustMax = f.GustMax,
                                    Source = sourceName,
                                    FetchedAt = DateTime.UtcNow
                                });
                            }
                            else
                            {
                                tracked.TempMax = f.TempMax;
                                tracked.TempMin = f.TempMin;
                                tracked.PrecipSum = f.PrecipSum;
                                tracked.GustMax = f.GustMax;
                                tracked.FetchedAt = DateTime.UtcNow;
                            }
                        }
                    }
                    await _db.SaveChangesAsync();
                }
                else if (cachedRecords.Count > 0)
                {
                    // Fallback to stale
                    isStale = true;
                    forecasts = cachedRecords.Select(w => new WeatherDayForecast(w.Date, w.TempMax, w.TempMin, w.PrecipSum, w.GustMax)).ToList();
                }
                else
                {
                    return new WeatherInsightResponseDto
                    {
                        LocationMissing = false,
                        WeatherAvailable = false
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed fetching fresh weather forecast, checking cache fallback");
                if (cachedRecords.Count > 0)
                {
                    isStale = true;
                    forecasts = cachedRecords.Select(w => new WeatherDayForecast(w.Date, w.TempMax, w.TempMin, w.PrecipSum, w.GustMax)).ToList();
                }
                else
                {
                    return new WeatherInsightResponseDto
                    {
                        LocationMissing = false,
                        WeatherAvailable = false
                    };
                }
            }
        }

        // Thresholds from config
        var tSection = _config.GetSection("Weather:Thresholds");
        decimal rainPrecip = tSection.GetValue<decimal>("RainPrecipMm", 10.0m);
        int prolongedRainDays = tSection.GetValue<int>("ProlongedRainDays", 3);
        decimal stormGust = tSection.GetValue<decimal>("StormGustKmh", 60.0m);
        decimal stormPrecip = tSection.GetValue<decimal>("StormPrecipMm", 30.0m);
        decimal hotTemp = tSection.GetValue<decimal>("HotTempMax", 35.0m);
        decimal coldTemp = tSection.GetValue<decimal>("ColdTempMin", 15.0m);

        var evaluator = new WeatherConditionEvaluator(rainPrecip, prolongedRainDays, stormGust, stormPrecip, hotTemp, coldTemp);
        var activeConditions = evaluator.Evaluate(forecasts);

        var conditionDtos = activeConditions.Select(c => new WeatherConditionDto
        {
            Condition = c.Condition,
            StartDate = c.StartDate.ToString("yyyy-MM-dd"),
            Reason = c.Reason
        }).ToList();

        // 28 days sales aggregation via single query
        var cutoffDate = DateTime.UtcNow.AddDays(-28);
        var salesData = await _db.OrderItems
            .Where(i => !i.Cancelled &&
                        (i.Order.Status == OrderStatus.Completed || i.Order.Status == OrderStatus.PartiallyReturned) &&
                        i.Order.CreatedAt >= cutoffDate)
            .GroupBy(i => i.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                TotalQtySold28Days = g.Sum(i => i.Qty)
            })
            .ToListAsync();

        var salesDict = salesData.ToDictionary(x => x.ProductId, x => x.TotalQtySold28Days);
        var productIdsWithSales = salesDict.Keys.ToList();

        var products = await _db.Products
            .Include(p => p.Category)
            .Where(p => productIdsWithSales.Contains(p.Id) && p.IsActive)
            .ToListAsync();

        // Category factors configuration
        var cfSection = _config.GetSection("Weather:CategoryFactors");
        var categoryFactorsMap = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        foreach (var catChild in cfSection.GetChildren())
        {
            var catName = catChild.Key;
            var factors = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var fChild in catChild.GetChildren())
            {
                if (decimal.TryParse(fChild.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var val))
                {
                    factors[fChild.Key] = val;
                }
            }
            categoryFactorsMap[catName] = factors;
        }

        var activeConditionNames = activeConditions.Select(c => c.Condition).ToHashSet(StringComparer.OrdinalIgnoreCase);

                // A1-2: du bao LightGBM (neu ai-service dung duoc); nguoc lai giu cong thuc he so A1-1
        IReadOnlyDictionary<int, decimal>? mlTotals = null;
        if (_forecastClient != null && days >= 1 && days <= 3)
        {
            try
            {
                var localToday = DateTime.UtcNow.AddHours(7).Date;
                var wanted = forecasts.Where(f => f.Date.Date >= localToday).OrderBy(f => f.Date).Take(days).ToList();
                bool contiguous = wanted.Count == days &&
                                  wanted.Select((f, i) => f.Date.Date == localToday.AddDays(i)).All(ok => ok);
                if (contiguous)
                {
                    var candidates = products.Where(p =>
                        categoryFactorsMap.TryGetValue(p.Category?.Name ?? "Khác", out var cf) &&
                        activeConditions.Any(c => cf.ContainsKey(c.Condition))).ToList();
                    if (candidates.Count > 0)
                    {
                        var candidateIds = candidates.Select(p => p.Id).ToList();
                        var fromUtc = localToday.AddDays(-35).AddHours(-7);
                        var rows = await _db.OrderItems
                            .Where(i => !i.Cancelled && candidateIds.Contains(i.ProductId) &&
                                        (i.Order.Status == OrderStatus.Completed || i.Order.Status == OrderStatus.PartiallyReturned) &&
                                        i.Order.CreatedAt >= fromUtc)
                            .Select(i => new { i.ProductId, i.Order.CreatedAt, i.Qty })
                            .ToListAsync();
                        var byProduct = rows.GroupBy(r => r.ProductId).ToDictionary(
                            g => g.Key,
                            g => (IReadOnlyDictionary<DateTime, decimal>)g
                                .GroupBy(r => r.CreatedAt.AddHours(7).Date)
                                .ToDictionary(x => x.Key, x => x.Sum(r => r.Qty)));
                        var empty = new Dictionary<DateTime, decimal>();
                        var inputs = candidates.Select(p => new ProductDemandInput(
                            p.Id, p.Category?.Name ?? "Khác",
                            byProduct.TryGetValue(p.Id, out var s) ? s : empty)).ToList();
                        mlTotals = await _forecastClient.ForecastTotalsAsync(wanted, inputs);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Du bao A1-2 loi, quay ve cong thuc he so");
                mlTotals = null;
            }
        }

        var recommendations = new List<RestockRecommendationDto>();
        var groupedByCat = products.GroupBy(p => p.Category?.Name ?? "Khác");

        foreach (var catGroup in groupedByCat)
        {
            string catName = catGroup.Key;
            bool hasFactors = categoryFactorsMap.TryGetValue(catName, out var catFactors);

            var catRecs = new List<RestockRecommendationDto>();

            foreach (var prod in catGroup)
            {
                decimal dailyAvg = salesDict.GetValueOrDefault(prod.Id, 0m) / 28m;
                decimal combinedFactor = 1.0m;
                var matchedReasons = new List<string>();

                if (hasFactors && catFactors != null)
                {
                    foreach (var cond in activeConditions)
                    {
                        if (catFactors.TryGetValue(cond.Condition, out var fVal))
                        {
                            combinedFactor *= fVal;
                            matchedReasons.Add($"{cond.Condition} (x{fVal})");
                        }
                    }
                }

                combinedFactor = Math.Clamp(combinedFactor, 0.5m, 2.0m);

                if (combinedFactor != 1.0m && matchedReasons.Count > 0)
                {
                    bool usedMl = mlTotals != null && mlTotals.ContainsKey(prod.Id);
                    decimal needed = usedMl ? mlTotals![prod.Id] : dailyAvg * days * combinedFactor;
                    decimal suggested = Math.Max(0m, Math.Ceiling(needed - prod.CurrentStock));

                    catRecs.Add(new RestockRecommendationDto
                    {
                        ProductId = prod.Id,
                        Name = prod.Name,
                        CategoryName = catName,
                        Coefficient = Math.Round(combinedFactor, 2),
                        Reason = string.Join(", ", matchedReasons) + (usedMl ? " | dự báo LightGBM (dữ liệu mô phỏng)" : ""),
                        SuggestedQty = suggested,
                        CurrentStock = prod.CurrentStock
                    });
                }
            }

            // Top 20 per category, sorted by SuggestedQty descending
            var topCatRecs = catRecs.OrderByDescending(r => r.SuggestedQty).ThenBy(r => r.ProductId).Take(20);
            recommendations.AddRange(topCatRecs);
        }

        return new WeatherInsightResponseDto
        {
            LocationMissing = false,
            WeatherAvailable = forecasts.Count > 0,
            IsStale = isStale,
            Source = sourceName,
            Conditions = conditionDtos,
            Recommendations = recommendations
        };
    }
}
