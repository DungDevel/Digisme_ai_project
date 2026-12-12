using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;

namespace PosApi.Controllers;

[ApiController]
[Route("api/v1/settings")]
[Authorize(Policy = "AllRoles")]
public class SettingsController : ControllerBase
{
    private readonly AppDbContext _db;
    public SettingsController(AppDbContext db) => _db = db;

    [HttpGet("store-profile")]
    public async Task<IActionResult> GetStoreProfile()
    {
        var setting = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null)
        {
            setting = new StoreSetting { Id = 1, StoreName = "DigiSME POS Store", StoreType = "Retail" };
            _db.StoreSettings.Add(setting);
            await _db.SaveChangesAsync();
        }

        bool isFAndB = string.Equals(setting.StoreType, "FandB", StringComparison.OrdinalIgnoreCase);

        return Ok(new {
            storeName = setting.StoreName,
            address = setting.Address,
            storeType = setting.StoreType,
            vietQrBankCode = setting.VietQrBankCode,
            vietQrAccountNo = setting.VietQrAccountNo,
            vietQrAccountName = setting.VietQrAccountName,
            vatRatePercent = setting.VatRatePercent,
            featureFlags = new {
                enableTables = isFAndB,
                enableRooms = isFAndB,
                enableRecipes = isFAndB,
                enableBarcode = !isFAndB,
                enableMultiWarehouse = true
            }
        });
    }

    [HttpPut("store-profile")]
    [Authorize(Roles = "Manager")]
    public async Task<IActionResult> UpdateStoreProfile([FromBody] StoreProfileUpdateRequest req)
    {
        var setting = await _db.StoreSettings.FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null)
        {
            setting = new StoreSetting { Id = 1 };
            _db.StoreSettings.Add(setting);
        }

        if (!string.IsNullOrWhiteSpace(req.StoreName)) setting.StoreName = req.StoreName.Trim();
        if (req.Address != null) setting.Address = req.Address.Trim();
        if (!string.IsNullOrWhiteSpace(req.StoreType))
        {
            var st = req.StoreType.Trim();
            if (st != "Retail" && st != "FandB")
                return BadRequest(new { error = "StoreType chỉ nhận 'Retail' hoặc 'FandB'" });
            setting.StoreType = st;
        }
        if (req.VietQrBankCode != null) setting.VietQrBankCode = req.VietQrBankCode.Trim();
        if (req.VietQrAccountNo != null) setting.VietQrAccountNo = req.VietQrAccountNo.Trim();
        if (req.VietQrAccountName != null) setting.VietQrAccountName = req.VietQrAccountName.Trim();
        if (req.VatRatePercent.HasValue) setting.VatRatePercent = req.VatRatePercent.Value;
        setting.UpdatedAt = DateTime.UtcNow;

        var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        PosLogService.Write(_db, "STORE_PROFILE_UPDATED", userId, "settings", "1");
        await _db.SaveChangesAsync();

        return Ok(new { message = "Cập nhật cấu hình cửa hàng thành công", setting });
    }

    [HttpGet("stock-take-thresholds")]
    [Authorize(Policy = "AnyRole")]
    public async Task<IActionResult> GetStockTakeThresholds()
    {
        var setting = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
        decimal autoLimit = setting?.StockTakeAutoLimit > 0 ? setting.StockTakeAutoLimit : 200000m;
        decimal managerLimit = setting?.StockTakeManagerLimit > 0 ? setting.StockTakeManagerLimit : 1000000m;
        return Ok(new StockTakeThresholdsResponse(autoLimit, managerLimit));
    }

    [HttpPut("stock-take-thresholds")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> UpdateStockTakeThresholds([FromBody] StockTakeThresholdsRequest req)
    {
        var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null || !user.IsOwner)
            throw new BusinessRuleException("Chỉ Store Owner mới có quyền cấu hình ngưỡng duyệt kiểm kê");

        if (req.AutoLimit <= 0 || req.AutoLimit >= req.ManagerLimit)
            throw new BusinessRuleException("Ngưỡng tự động phải > 0 và nhỏ hơn ngưỡng Manager");

        var setting = await _db.StoreSettings.FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null)
        {
            setting = new StoreSetting { Id = 1 };
            _db.StoreSettings.Add(setting);
        }

        setting.StockTakeAutoLimit = req.AutoLimit;
        setting.StockTakeManagerLimit = req.ManagerLimit;
        setting.UpdatedAt = DateTime.UtcNow;

        PosLogService.Write(_db, "STOCK_TAKE_THRESHOLDS_UPDATED", userId, "settings", "1");
        await _db.SaveChangesAsync();

        return Ok(new { message = "Cập nhật ngưỡng duyệt kiểm kê thành công", autoLimit = setting.StockTakeAutoLimit, managerLimit = setting.StockTakeManagerLimit });
    }

    [HttpGet("location")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> GetStoreLocation()
    {
        var setting = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == 1);
        return Ok(new
        {
            latitude = setting?.Latitude,
            longitude = setting?.Longitude,
            province = setting?.Province,
            locationSource = setting?.LocationSource,
            locationConfirmedAt = setting?.LocationConfirmedAt
        });
    }

    [HttpPut("location")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> UpdateStoreLocation([FromBody] StoreLocationUpdateRequest req)
    {
        if (req == null)
        {
            return BadRequest(new { error = "Request body không được để trống" });
        }

        bool hasLat = req.Latitude.HasValue;
        bool hasLon = req.Longitude.HasValue;
        if (hasLat != hasLon)
        {
            return BadRequest(new { error = "Latitude và Longitude phải cùng có hoặc cùng không" });
        }

        if (hasLat && hasLon)
        {
            double lat = req.Latitude!.Value;
            double lon = req.Longitude!.Value;
            if (lat < 8.0 || lat > 24.0 || lon < 102.0 || lon > 110.0)
            {
                return BadRequest(new { error = "Tọa độ nằm ngoài khung Việt Nam (Latitude: 8..24, Longitude: 102..110)" });
            }
        }

        if (!string.IsNullOrWhiteSpace(req.LocationSource))
        {
            var validSources = new[] { "gps", "pin", "address", "manual" };
            if (!validSources.Contains(req.LocationSource.Trim().ToLowerInvariant()))
            {
                return BadRequest(new { error = "LocationSource không hợp lệ (phải là gps, pin, address, manual)" });
            }
        }

        var setting = await _db.StoreSettings.FirstOrDefaultAsync(s => s.Id == 1);
        if (setting == null)
        {
            setting = new StoreSetting { Id = 1 };
            _db.StoreSettings.Add(setting);
        }

        bool latChanged = hasLat && setting.Latitude != req.Latitude;
        bool lonChanged = hasLon && setting.Longitude != req.Longitude;

        if (hasLat) setting.Latitude = req.Latitude;
        if (hasLon) setting.Longitude = req.Longitude;
        if (req.Province != null) setting.Province = req.Province.Trim();
        if (req.LocationSource != null) setting.LocationSource = req.LocationSource.Trim().ToLowerInvariant();
        setting.LocationConfirmedAt = DateTime.UtcNow;
        setting.UpdatedAt = DateTime.UtcNow;

        if (latChanged || lonChanged)
        {
            var todayVn = VnTime.StartOfVnDayUtc(DateTime.UtcNow);
            var oldForecasts = await _db.WeatherDailies
                .Where(w => w.Kind == "Forecast" && w.Date >= todayVn)
                .ToListAsync();
            if (oldForecasts.Count > 0)
            {
                _db.WeatherDailies.RemoveRange(oldForecasts);
            }
        }

        var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        PosLogService.Write(_db, "STORE_LOCATION_UPDATED", userId, "settings", "1");
        await _db.SaveChangesAsync();

        return Ok(new
        {
            message = "Cập nhật vị trí cửa hàng thành công",
            latitude = setting.Latitude,
            longitude = setting.Longitude,
            province = setting.Province,
            locationSource = setting.LocationSource,
            locationConfirmedAt = setting.LocationConfirmedAt
        });
    }
}

public record StoreLocationUpdateRequest(
    double? Latitude,
    double? Longitude,
    string? Province,
    string? LocationSource
);

public record StoreProfileUpdateRequest(
    string? StoreName,
    string? Address,
    string? StoreType,
    string? VietQrBankCode,
    string? VietQrAccountNo,
    string? VietQrAccountName,
    decimal? VatRatePercent
);
