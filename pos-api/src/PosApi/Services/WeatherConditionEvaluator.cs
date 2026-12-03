namespace PosApi.Services;

public record WeatherConditionResult(string Condition, DateTime StartDate, string Reason);

public class WeatherConditionEvaluator
{
    private readonly decimal _rainPrecipMm;
    private readonly int _prolongedRainDays;
    private readonly decimal _stormGustKmh;
    private readonly decimal _stormPrecipMm;
    private readonly decimal _hotTempMax;
    private readonly decimal _coldTempMin;

    public WeatherConditionEvaluator(
        decimal rainPrecipMm = 10.0m,
        int prolongedRainDays = 3,
        decimal stormGustKmh = 60.0m,
        decimal stormPrecipMm = 30.0m,
        decimal hotTempMax = 35.0m,
        decimal coldTempMin = 15.0m)
    {
        _rainPrecipMm = rainPrecipMm;
        _prolongedRainDays = prolongedRainDays;
        _stormGustKmh = stormGustKmh;
        _stormPrecipMm = stormPrecipMm;
        _hotTempMax = hotTempMax;
        _coldTempMin = coldTempMin;
    }

    public IReadOnlyList<WeatherConditionResult> Evaluate(IReadOnlyList<WeatherDayForecast> days)
    {
        var results = new List<WeatherConditionResult>();
        if (days == null || days.Count == 0) return results;

        var sorted = days.OrderBy(d => d.Date).ToList();

        // 1. Storm: GustMax >= stormGustKmh && PrecipSum >= stormPrecipMm on same day
        foreach (var d in sorted)
        {
            if (d.GustMax >= _stormGustKmh && d.PrecipSum >= _stormPrecipMm)
            {
                results.Add(new WeatherConditionResult("Storm", d.Date, $"Gió giật {d.GustMax} km/h (>= {_stormGustKmh}) và lượng mưa {d.PrecipSum} mm (>= {_stormPrecipMm})"));
                break;
            }
        }

        // 2. ProlongedRain: >= prolongedRainDays consecutive days with PrecipSum >= rainPrecipMm
        int consecutiveRain = 0;
        DateTime? prolongedStart = null;
        foreach (var d in sorted)
        {
            if (d.PrecipSum >= _rainPrecipMm)
            {
                if (consecutiveRain == 0) prolongedStart = d.Date;
                consecutiveRain++;
            }
            else
            {
                consecutiveRain = 0;
                prolongedStart = null;
            }

            if (consecutiveRain >= _prolongedRainDays)
            {
                results.Add(new WeatherConditionResult("ProlongedRain", prolongedStart!.Value, $"{consecutiveRain} ngày liên tiếp mưa lượng >= {_rainPrecipMm} mm"));
                break;
            }
        }

        // 3. Rain: any day with PrecipSum >= rainPrecipMm
        foreach (var d in sorted)
        {
            if (d.PrecipSum >= _rainPrecipMm)
            {
                results.Add(new WeatherConditionResult("Rain", d.Date, $"Lượng mưa ngày {d.Date:yyyy-MM-dd} là {d.PrecipSum} mm (>= {_rainPrecipMm})"));
                break;
            }
        }

        // 4. Hot: any day with TempMax >= hotTempMax
        foreach (var d in sorted)
        {
            if (d.TempMax >= _hotTempMax)
            {
                results.Add(new WeatherConditionResult("Hot", d.Date, $"Nhiệt độ cao nhất {d.TempMax}°C (>= {_hotTempMax}°C)"));
                break;
            }
        }

        // 5. Cold: any day with TempMin <= coldTempMin
        foreach (var d in sorted)
        {
            if (d.TempMin <= _coldTempMin)
            {
                results.Add(new WeatherConditionResult("Cold", d.Date, $"Nhiệt độ thấp nhất {d.TempMin}°C (<= {_coldTempMin}°C)"));
                break;
            }
        }

        return results;
    }
}
