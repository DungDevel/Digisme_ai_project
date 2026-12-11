using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PosApi.Services;

namespace PosApi.Controllers;

[ApiController]
[Route("api/v1/restock")]
[Authorize(Policy = "ManagerOnly")]
public class WeatherRecommendationsController : ControllerBase
{
    private readonly IWeatherRestockService _weatherRestockService;

    public WeatherRecommendationsController(IWeatherRestockService weatherRestockService)
    {
        _weatherRestockService = weatherRestockService;
    }

    [HttpGet("weather-insights")]
    [ProducesResponseType(typeof(WeatherInsightResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetWeatherInsights([FromQuery] int days = 3)
    {
        if (days < 1 || days > 7)
        {
            return BadRequest(new { error = "Số ngày dự báo (days) phải từ 1 đến 7" });
        }

        var result = await _weatherRestockService.GetWeatherInsightsAsync(days);
        return Ok(result);
    }

    [HttpGet("weather-insights/products/{productId:int}")]
    [ProducesResponseType(typeof(ProductWeatherHintResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetProductWeatherHint(int productId, [FromQuery] int days = 3)
    {
        if (days < 1 || days > 7)
        {
            return BadRequest(new { error = "Số ngày dự báo (days) phải từ 1 đến 7" });
        }

        var result = await _weatherRestockService.GetProductWeatherHintAsync(productId, days);
        if (result == null)
        {
            return NotFound(new { error = $"Sản phẩm {productId} không tồn tại" });
        }
        return Ok(result);
    }
}
