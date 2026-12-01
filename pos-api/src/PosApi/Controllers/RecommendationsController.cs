using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PosApi.Data;
using PosApi.Services;

namespace PosApi.Controllers;

[ApiController]
[Route("api/v1/recommendations")]
[Authorize(Policy = "AllRoles")]
public class RecommendationsController : ControllerBase
{
    private readonly ICrossSellService _crossSellService;
    private readonly AppDbContext _db;

    public RecommendationsController(ICrossSellService crossSellService, AppDbContext db)
    {
        _crossSellService = crossSellService;
        _db = db;
    }

    [HttpGet("cross-sell")]
    [ProducesResponseType(typeof(IEnumerable<CrossSellRecommendationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCrossSell([FromQuery] int[] productIds, [FromQuery] int limit = 3)
    {
        if (limit < 1 || limit > 5)
        {
            return BadRequest(new { error = "Limit phải từ 1 đến 5" });
        }

        if (productIds == null || productIds.Length == 0)
        {
            return BadRequest(new { error = "Danh sách productIds không được để trống" });
        }

        if (productIds.Length > 50)
        {
            return BadRequest(new { error = "Số lượng productIds tối đa là 50" });
        }

        var distinctIds = productIds.Distinct().ToList();
        var existingIds = await _db.Products
            .Where(p => distinctIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync();

        if (existingIds.Count == 0)
        {
            return BadRequest(new { error = "Không tìm thấy sản phẩm nào trong cơ sở dữ liệu với các ID đã cung cấp" });
        }

        var recommendations = await _crossSellService.GetRecommendationsAsync(existingIds, limit);
        return Ok(recommendations);
    }
}
