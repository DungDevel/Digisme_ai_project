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
    public StoreLocationDto? Location { get; set; }
    public CurrentWeatherDto? Current { get; set; }
    public List<DailyForecastDto> Forecast { get; set; } = new();
    public List<RestockRecommendationDto> TopRestock { get; set; } = new();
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

public class WeatherSummaryDayDto
{
    public string Date { get; set; } = string.Empty;
    public decimal TempMax { get; set; }
    public decimal TempMin { get; set; }
    public decimal PrecipSum { get; set; }
    public decimal GustMax { get; set; }
}

public class ProductWeatherHintResponseDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public bool Available { get; set; } = true;
    public string UnavailableReason { get; set; } = "None"; // None, LocationMissing, WeatherUnavailable
    public int Days { get; set; }
    public decimal CurrentStock { get; set; }
    public decimal SuggestedQty { get; set; }
    public string Source { get; set; } = "formula"; // ai or formula
    public string SourceNote { get; set; } = string.Empty;
    public List<WeatherSummaryDayDto> WeatherSummary { get; set; } = new();
    public List<WeatherConditionDto> Conditions { get; set; } = new();
    public string Reason { get; set; } = string.Empty;
    public string Attribution { get; set; } = "Weather data by Open-Meteo.com (CC BY 4.0)";
}

public interface IWeatherRestockService
{
    Task<WeatherInsightResponseDto> GetWeatherInsightsAsync(int days);
    Task<ProductWeatherHintResponseDto?> GetProductWeatherHintAsync(int productId, int days);
}

public class WeatherRestockService : IWeatherRestockService
{
    private readonly AppDbContext _db;
    private readonly IWeatherProvider _weatherProvider;
    private readonly IConfiguration _config;
    private readonly ILogger<WeatherRestockService> _logger;
    private readonly IDemandForecastClient? _forecastClient;
    private readonly TimeProvider _timeProvider;
    private readonly ICurrentWeatherService? _currentWeather;

    public WeatherRestockService(
        AppDbContext db,
        IWeatherProvider weatherProvider,
        IConfiguration config,
        ILogger<WeatherRestockService> logger,
        IDemandForecastClient? forecastClient = null,
        TimeProvider? timeProvider = null,
        ICurrentWeatherService? currentWeather = null)
    {
        _db = db;
        _weatherProvider = weatherProvider;
        _config = config;
        _logger = logger;
        _forecastClient = forecastClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _currentWeather = currentWeather;
    }

    private DateTime GetVnToday()
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var vnDate = VnTime.ToVnTime(utcNow).Date;
        return DateTime.SpecifyKind(vnDate, DateTimeKind.Utc);
    }

    private async Task<(IReadOnlyList<WeatherDayForecast> Forecasts, bool IsStale)> GetOrFetchForecastsAsync(
        double lat, double lon, int days, string sourceName)
    {
        var todayVn = GetVnToday();
        var cachedRecords = await _db.WeatherDailies
            .Where(w => w.Source == sourceName && w.Date >= todayVn)
            .OrderBy(w => w.Date)
            .ToListAsync();

        bool needsFetch = true;
        bool isStale = false;
        var forecasts = new List<WeatherDayForecast>();

        if (cachedRecords.Count >= days)
        {
            bool hasAllDays = true;
            for (int i = 0; i < days; i++)
            {
                var expectedDate = todayVn.AddDays(i);
                if (!cachedRecords.Any(w => w.Date >= expectedDate && w.Date < expectedDate.AddDays(1)))
                {
                    hasAllDays = false;
                    break;
                }
            }

            if (hasAllDays)
            {
                var latestFetchedAt = cachedRecords.Max(w => w.FetchedAt);
                if (_timeProvider.GetUtcNow().UtcDateTime - latestFetchedAt <= TimeSpan.FromHours(6))
                {
                    needsFetch = false;
                    forecasts = cachedRecords
                        .Where(w => w.Date >= todayVn && w.Date < todayVn.AddDays(days))
                        .Select(w => new WeatherDayForecast(w.Date, w.TempMax, w.TempMin, w.PrecipSum, w.GustMax))
                        .OrderBy(f => f.Date)
                        .ToList();
                }
            }
        }

        if (needsFetch)
        {
            try
            {
                var fresh = await _weatherProvider.GetDailyForecastAsync(lat, lon, Math.Max(days, 3));
                if (fresh != null && fresh.Count > 0)
                {
                    forecasts = fresh.Take(days).ToList();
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
                    isStale = true;
                    forecasts = cachedRecords
                        .Where(w => w.Date >= todayVn)
                        .Select(w => new WeatherDayForecast(w.Date, w.TempMax, w.TempMin, w.PrecipSum, w.GustMax))
                        .Take(days)
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed fetching fresh weather forecast, checking cache fallback");
                if (cachedRecords.Count > 0)
                {
                    isStale = true;
                    forecasts = cachedRecords
                        .Where(w => w.Date >= todayVn)
                        .Select(w => new WeatherDayForecast(w.Date, w.TempMax, w.TempMin, w.PrecipSum, w.GustMax))
                        .Take(days)
                        .ToList();
                }
            }
        }

        return (forecasts, isStale);
    }

    public async Task<WeatherInsightResponseDto> GetWeatherInsightsAsync(int days)
    {
        var setting = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null || !setting.Latitude.HasValue || !setting.Longitude.HasValue)
        {
            return new WeatherInsightResponseDto
            {
                LocationMissing = true,
                WeatherAvailable = false,
                TopRestock = await GetTopRestockAsync(new List<RestockRecommendationDto>())
            };
        }

        double lat = setting.Latitude.Value;
        double lon = setting.Longitude.Value;
        string sourceName = _config["Weather:Provider"] ?? "OpenMeteo";

        var location = new StoreLocationDto
        {
            Address = setting.Address,
            Province = setting.Province,
            Latitude = lat,
            Longitude = lon
        };

        // Thời tiết hiện tại chỉ lấy khi dùng dữ liệu thật (không lấy ở chế độ Mock)
        LiveWeather? live = null;
        if (_currentWeather != null && sourceName.Equals("OpenMeteo", StringComparison.OrdinalIgnoreCase))
        {
            live = await _currentWeather.GetAsync(lat, lon, days);
        }

        var (forecasts, isStale) = await GetOrFetchForecastsAsync(lat, lon, days, sourceName);
        if (forecasts.Count == 0)
        {
            return new WeatherInsightResponseDto
            {
                LocationMissing = false,
                WeatherAvailable = false,
                Location = location,
                Current = live?.Current,
                Forecast = live?.Forecast ?? new(),
                TopRestock = await GetTopRestockAsync(new List<RestockRecommendationDto>())
            };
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
            var catNameKey = catChild.Key;
            var factors = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var fChild in catChild.GetChildren())
            {
                if (decimal.TryParse(fChild.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var val))
                {
                    factors[fChild.Key] = val;
                }
            }
            categoryFactorsMap[catNameKey] = factors;
        }

        // A1-2: du bao LightGBM
        IReadOnlyDictionary<int, decimal>? mlTotals = null;
        if (_forecastClient != null && days >= 1 && days <= 3)
        {
            try
            {
                var localToday = VnTime.ToVnDate(DateTime.UtcNow);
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
                        var fromUtc = VnTime.StartOfVnDayUtc(localToday.AddDays(-35));
                        var rows = await _db.OrderItems
                            .Where(i => !i.Cancelled && candidateIds.Contains(i.ProductId) &&
                                        (i.Order.Status == OrderStatus.Completed || i.Order.Status == OrderStatus.PartiallyReturned) &&
                                        i.Order.CreatedAt >= fromUtc)
                            .Select(i => new { i.ProductId, i.Order.CreatedAt, i.Qty })
                            .ToListAsync();
                        var byProduct = rows.GroupBy(r => r.ProductId).ToDictionary(
                            g => g.Key,
                            g => (IReadOnlyDictionary<DateTime, decimal>)g
                                .GroupBy(r => VnTime.ToVnDate(r.CreatedAt))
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
            string catNameKey = catGroup.Key;
            bool hasFactors = categoryFactorsMap.TryGetValue(catNameKey, out var catFactors);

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
                    decimal suggested = Math.Max(0m, Math.Ceiling(needed - Math.Max(0m, prod.CurrentStock)));

                    catRecs.Add(new RestockRecommendationDto
                    {
                        ProductId = prod.Id,
                        Name = prod.Name,
                        CategoryName = catNameKey,
                        Coefficient = Math.Round(combinedFactor, 2),
                        Reason = string.Join(", ", matchedReasons) + (usedMl ? " | dự báo LightGBM (dữ liệu mô phỏng)" : ""),
                        SuggestedQty = suggested,
                        CurrentStock = Math.Max(0m, prod.CurrentStock)
                    });
                }
            }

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
            Recommendations = recommendations,
            Location = location,
            Current = live?.Current,
            Forecast = live?.Forecast ?? forecasts.Select(f => new DailyForecastDto
            {
                Date = f.Date.ToString("yyyy-MM-dd"),
                TempMin = f.TempMin,
                TempMax = f.TempMax,
                RainMm = f.PrecipSum
            }).ToList(),
            TopRestock = await GetTopRestockAsync(recommendations)
        };
    }

    // Luôn trả về tối đa 10 mặt hàng: ưu tiên theo thời tiết, sau đó theo mức độ sắp hết
    private async Task<List<RestockRecommendationDto>> GetTopRestockAsync(
        List<RestockRecommendationDto> weatherRecommendations)
    {
        const int salesDays = 28;   // số ngày dùng để tính sức bán
        const int coverDays = 14;   // nhập đủ bán trong bao nhiêu ngày
        const int maxItems = 10;

        var result = weatherRecommendations
            .Where(r => r.SuggestedQty > 0)
            .OrderByDescending(r => r.SuggestedQty)
            .Take(maxItems)
            .ToList();
        if (result.Count >= maxItems) return result;

        var sold = _db.OrderItems.Where(i => !i.Cancelled &&
            (i.Order.Status == OrderStatus.Completed || i.Order.Status == OrderStatus.PartiallyReturned));

        // Nếu dữ liệu cũ (demo), tính lùi từ đơn hàng mới nhất
        var latest = await sold.MaxAsync(i => (DateTime?)i.Order.CreatedAt) ?? DateTime.UtcNow;
        var from = latest.AddDays(-salesDays);

        var sales = await sold
            .Where(i => i.Order.CreatedAt >= from)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(i => i.Qty) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Qty);

        var taken = result.Select(r => r.ProductId).ToHashSet();
        var products = await _db.Products.AsNoTracking()
            .Include(p => p.Category)
            .Where(p => p.IsActive)
            .ToListAsync();

        var fill = products
            .Where(p => !taken.Contains(p.Id))
            .Select(p =>
            {
                decimal stock = Math.Max(0m, p.CurrentStock);
                decimal avg = sales.GetValueOrDefault(p.Id, 0m) / salesDays;
                decimal? daysLeft = avg > 0 ? stock / avg : null;
                decimal qty = Math.Max(0m, Math.Ceiling(avg * coverDays + p.MinStock - stock));
                return new { Product = p, Stock = stock, Avg = avg, DaysLeft = daysLeft, Qty = qty };
            })
            .Where(x => x.Avg > 0 || x.Qty > 0)
            .OrderByDescending(x => x.Qty > 0)
            .ThenBy(x => x.DaysLeft ?? decimal.MaxValue)
            .ThenByDescending(x => x.Avg)
            .Take(maxItems - result.Count)
            .Select(x => new RestockRecommendationDto
            {
                ProductId = x.Product.Id,
                Name = x.Product.Name,
                CategoryName = x.Product.Category?.Name ?? "Khác",
                Coefficient = 1.0m,
                CurrentStock = x.Stock,
                SuggestedQty = x.Qty,
                Reason = (x.DaysLeft.HasValue
                        ? $"Bán trung bình {x.Avg:0.#}/ngày, còn đủ khoảng {x.DaysLeft.Value:0.#} ngày"
                        : $"Tồn kho dưới mức tối thiểu ({x.Product.MinStock:0.#})")
                    + (x.Qty > 0 ? "" : ". Chưa cần nhập, nên theo dõi")
            });

        result.AddRange(fill);
        return result;
    }

    public async Task<ProductWeatherHintResponseDto?> GetProductWeatherHintAsync(int productId, int days)
    {
        var setting = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null || !setting.Latitude.HasValue || !setting.Longitude.HasValue)
        {
            var pMissing = await _db.Products.Include(p => p.Units).ThenInclude(u => u.Unit).FirstOrDefaultAsync(p => p.Id == productId);
            if (pMissing == null) return null;
            string baseUnitMissing = pMissing.Units.FirstOrDefault(u => u.IsBase)?.Unit?.Name ?? "cái";
            return new ProductWeatherHintResponseDto
            {
                ProductId = pMissing.Id,
                ProductName = pMissing.Name,
                Unit = baseUnitMissing,
                Available = false,
                UnavailableReason = "LocationMissing",
                Days = days,
                CurrentStock = Math.Max(0m, pMissing.CurrentStock),
                SuggestedQty = 0m,
                Source = "formula",
                SourceNote = "Chưa cấu hình vị trí cửa hàng",
                Reason = "Cửa hàng chưa cấu hình tọa độ vĩ độ/kinh độ."
            };
        }

        double lat = setting.Latitude.Value;
        double lon = setting.Longitude.Value;
        string sourceName = _config["Weather:Provider"] ?? "OpenMeteo";

        var (forecasts, isStale) = await GetOrFetchForecastsAsync(lat, lon, days, sourceName);

        var product = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Units).ThenInclude(u => u.Unit)
            .FirstOrDefaultAsync(p => p.Id == productId);

        if (product == null) return null;

        string baseUnit = product.Units.FirstOrDefault(u => u.IsBase)?.Unit?.Name ?? "cái";
        decimal currentStock = Math.Max(0m, product.CurrentStock);

        if (forecasts.Count == 0)
        {
            return new ProductWeatherHintResponseDto
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Unit = baseUnit,
                Available = false,
                UnavailableReason = "WeatherUnavailable",
                Days = days,
                CurrentStock = currentStock,
                SuggestedQty = 0m,
                Source = "formula",
                SourceNote = "Không lấy được dữ liệu thời tiết",
                Reason = "Thời tiết tạm thời không khả dụng."
            };
        }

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

        var weatherSummary = forecasts.Select(f => new WeatherSummaryDayDto
        {
            Date = f.Date.ToString("yyyy-MM-dd"),
            TempMax = f.TempMax,
            TempMin = f.TempMin,
            PrecipSum = f.PrecipSum,
            GustMax = f.GustMax
        }).ToList();

        var cutoffDate = DateTime.UtcNow.AddDays(-28);
        var totalSold28Days = await _db.OrderItems
            .Where(i => !i.Cancelled && i.ProductId == productId &&
                        (i.Order.Status == OrderStatus.Completed || i.Order.Status == OrderStatus.PartiallyReturned) &&
                        i.Order.CreatedAt >= cutoffDate)
            .SumAsync(i => (decimal?)i.Qty) ?? 0m;

        decimal dailyAvg = totalSold28Days / 28m;

        var cfSection = _config.GetSection("Weather:CategoryFactors");
        var categoryFactorsMap = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        foreach (var catChild in cfSection.GetChildren())
        {
            var catNameKey = catChild.Key;
            var factors = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var fChild in catChild.GetChildren())
            {
                if (decimal.TryParse(fChild.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var val))
                {
                    factors[fChild.Key] = val;
                }
            }
            categoryFactorsMap[catNameKey] = factors;
        }

        string productCategoryName = product.Category?.Name ?? "Khác";
        decimal combinedFactor = 1.0m;
        var matchedReasons = new List<string>();

        if (categoryFactorsMap.TryGetValue(productCategoryName, out var catFactors) && catFactors != null)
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

        bool useAi = _forecastClient != null && days >= 1 && days <= 3;
        decimal needed = 0m;
        string source = "formula";
        string sourceNote = "Sử dụng công thức hệ số quy tắc (days > 3 hoặc AI-service không khả dụng)";

        if (useAi)
        {
            try
            {
                var localToday = VnTime.ToVnDate(DateTime.UtcNow);
                var wanted = forecasts.Where(f => f.Date.Date >= localToday).OrderBy(f => f.Date).Take(days).ToList();
                bool contiguous = wanted.Count == days &&
                                  wanted.Select((f, i) => f.Date.Date == localToday.AddDays(i)).All(ok => ok);
                if (contiguous)
                {
                    var fromUtc = VnTime.StartOfVnDayUtc(localToday.AddDays(-35));
                    var rows = await _db.OrderItems
                        .Where(i => !i.Cancelled && i.ProductId == productId &&
                                    (i.Order.Status == OrderStatus.Completed || i.Order.Status == OrderStatus.PartiallyReturned) &&
                                    i.Order.CreatedAt >= fromUtc)
                        .Select(i => new { i.OrderId, i.Order.CreatedAt, i.Qty })
                        .ToListAsync();
                    var dailySales = rows
                        .GroupBy(r => VnTime.ToVnDate(r.CreatedAt))
                        .ToDictionary(x => x.Key, x => x.Sum(r => r.Qty));

                    var inputs = new[] { new ProductDemandInput(product.Id, productCategoryName, dailySales) };
                    var mlTotals = await _forecastClient.ForecastTotalsAsync(wanted, inputs);
                    if (mlTotals != null && mlTotals.ContainsKey(productId))
                    {
                        needed = mlTotals[productId];
                        source = "ai";
                        sourceNote = "Sử dụng dự báo AI LightGBM (ai-service)";
                    }
                }
            }
            catch
            {
                source = "formula";
                sourceNote = "AI-service lỗi, fallback về công thức hệ số quy tắc";
            }
        }

        if (source != "ai")
        {
            needed = dailyAvg * days * combinedFactor;
        }

        decimal suggestedQty = totalSold28Days == 0 ? 0m : Math.Max(0m, Math.Ceiling(needed - currentStock));

        string dynamicReason;
        if (totalSold28Days == 0)
        {
            dynamicReason = $"Sản phẩm chưa có lịch sử bán hàng trong 28 ngày qua, tồn kho hiện tại {currentStock} {baseUnit}, đề xuất nhập thêm 0 {baseUnit}.";
        }
        else if (matchedReasons.Count > 0)
        {
            dynamicReason = $"Thời tiết có các điều kiện: {string.Join(", ", matchedReasons)}; doanh số trung bình ngày {dailyAvg:N1}, tồn kho hiện tại {currentStock} {baseUnit}, đề xuất nhập thêm {suggestedQty} {baseUnit}.";
        }
        else
        {
            dynamicReason = $"Thời tiết bình thường, dựa trên doanh số trung bình ngày {dailyAvg:N1}, tồn kho hiện tại {currentStock} {baseUnit}, đề xuất nhập thêm {suggestedQty} {baseUnit}.";
        }

        if (source == "ai")
        {
            dynamicReason += " | dự báo LightGBM (AI)";
        }

        return new ProductWeatherHintResponseDto
        {
            ProductId = product.Id,
            ProductName = product.Name,
            Unit = baseUnit,
            Available = true,
            UnavailableReason = "None",
            Days = days,
            CurrentStock = currentStock,
            SuggestedQty = suggestedQty,
            Source = source,
            SourceNote = sourceNote,
            WeatherSummary = weatherSummary,
            Conditions = conditionDtos,
            Reason = dynamicReason,
            Attribution = "Weather data by Open-Meteo.com (CC BY 4.0)"
        };
    }
}
