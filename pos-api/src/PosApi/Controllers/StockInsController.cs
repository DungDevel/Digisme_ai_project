using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;

namespace PosApi.Controllers;

/// <summary>
/// M7. STOCK-IN / SUPPLIER INVOICES (OCR & Stock In Confirmation)
/// </summary>
[ApiController]
[Route("api/v1/stock-ins")]
[Authorize(Policy = "ManagerOrAccountant")]
public class StockInsController : ControllerBase
{
    private readonly IStockInService _stockInService;
    private readonly ILogger<StockInsController> _logger;

    public StockInsController(IStockInService stockInService, ILogger<StockInsController> logger)
    {
        _stockInService = stockInService;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedStockInResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetList(
        [FromQuery] int? warehouseId,
        [FromQuery] int? supplierId,
        [FromQuery] StockInStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        var result = await _stockInService.GetStockInsAsync(warehouseId, supplierId, status, page, pageSize);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(StockInResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(int id)
    {
        try
        {
            var stockIn = await _stockInService.GetStockInByIdAsync(id);
            if (stockIn == null)
            {
                // Fallback: check if it's an invoice
                var invoice = await _stockInService.GetInvoiceByIdAsync(id);
                return Ok(invoice);
            }
            return Ok(stockIn);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    [HttpPost]
    [Authorize(Policy = "ManagerOrAccountant")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public async Task<IActionResult> UploadInvoice(IFormFile file)
    {
        return StatusCode(StatusCodes.Status501NotImplemented, new { error = "OCR ảnh chưa được hỗ trợ; dùng import-xml" });

        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        if (file == null || file.Length == 0)
            return BadRequest(new { error = file == null ? "File không được để trống" : "File không có dữ liệu" });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".pdf"))
            return BadRequest(new { error = "Định dạng file không hỗ trợ (chỉ nhận .jpg, .jpeg, .png, .pdf)" });

        try
        {
            var invoice = await _stockInService.UploadInvoiceAsync(userId, file);
            return StatusCode(201, invoice);
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Lỗi upload hoặc OCR: {ex.Message}" });
        }
    }

    [HttpPost("import-xml")]
    [Authorize(Policy = "ManagerOrAccountant")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> ImportXml(IFormFile file)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        if (file == null || file.Length == 0)
            return BadRequest(new { error = "File XML không được để trống" });

        if (file.Length > 5 * 1024 * 1024)
            return BadRequest(new { error = "Dung lượng file tối đa 5MB" });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext != ".xml")
            return BadRequest(new { error = "Chỉ chấp nhận file định dạng .xml" });

        try
        {
            var result = await _stockInService.ImportEInvoiceXmlAsync(userId, file);
            return StatusCode(201, result);
        }
        catch (BusinessRuleException ex)
        {
            var msg = ex.Message;
            if (msg.StartsWith("SUPPLIER_NOT_FOUND"))
            {
                var parts = msg.Split('|');
                return UnprocessableEntity(new { error = "Không tìm thấy nhà cung cấp theo mã số thuế.", taxCode = parts.Length > 1 ? parts[1] : "", sellerName = parts.Length > 2 ? parts[2] : "" });
            }
            if (msg.StartsWith("INVOICE_DUPLICATE"))
            {
                var parts = msg.Split('|');
                int.TryParse(parts.Length > 1 ? parts[1] : "0", out var existingId);
                return Conflict(new { error = "Hóa đơn đã tồn tại trong hệ thống.", existingInvoiceId = existingId });
            }
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi import XML không mong muốn");
            return StatusCode(500, new { error = "File XML không hợp lệ hoặc bị từ chối vì lý do bảo mật" });
        }
    }

    [HttpPost("from-supplier-invoice/{id:int}")]
    [Authorize(Policy = "ManagerOrAccountant")]
    [ProducesResponseType(typeof(StockInResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateFromSupplierInvoice(int id, [FromBody] CreateStockFromInvoiceRequest req)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        try
        {
            var result = await _stockInService.CreateStockInFromSupplierInvoiceAsync(userId, id, req);
            return StatusCode(201, result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BusinessRuleException ex)
        {
            var msg = ex.Message;
            if (msg.StartsWith("SUPPLIER_NOT_FOUND"))
                return UnprocessableEntity(new { error = "Nhà cung cấp không còn tồn tại trong hệ thống." });
            if (msg.StartsWith("INVOICE_ALREADY_USED"))
            {
                var parts = msg.Split('|');
                int.TryParse(parts.Length > 1 ? parts[1] : "0", out var stockInId);
                return Conflict(new { error = "Hóa đơn này đã được tạo phiếu nhập kho.", stockInId });
            }
            if (msg.StartsWith("MISSING_PRODUCT_MAPPING"))
                return BadRequest(new { error = ex.Message });
            return BadRequest(new { error = ex.Message });
        }
        catch (ForbiddenException ex)
        {
            return StatusCode(403, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { error = $"Lỗi tạo phiếu nhập từ hóa đơn: {ex.Message}" });
        }
    }

    [HttpPost("manual")]
    [Authorize(Policy = "ManagerOrAccountant")]
    [ProducesResponseType(typeof(StockInResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateManual([FromBody] StockInCreateRequest req)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        try
        {
            var result = await _stockInService.CreateStockInDraftAsync(userId, req);
            return StatusCode(201, result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "ManagerOrAccountant")]
    [ProducesResponseType(typeof(StockInResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateDraft(int id, [FromBody] StockInUpdateRequest req)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        try
        {
            var result = await _stockInService.UpdateStockInDraftAsync(userId, id, req);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPut("{id:int}/items")]
    [Authorize(Policy = "ManagerOrAccountant")]
    public async Task<IActionResult> UpdateItems(int id, [FromBody] List<StockInItemRequest> items)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        try
        {
            var invoice = await _stockInService.UpdateInvoiceItemsAsync(userId, id, items);
            return Ok(invoice);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id:int}/confirm")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Confirm(int id, [FromBody] ConfirmStockInRequestDto? body)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        var idempotencyKey = Request.Headers["X-Idempotency-Key"].FirstOrDefault();

        try
        {
            // Check if this id is a Draft StockIn or a SupplierInvoice
            var stockIn = await _stockInService.GetStockInByIdAsync(id);
            if (stockIn != null && stockIn.Status == StockInStatus.Draft)
            {
                var result = await _stockInService.ConfirmStockInDraftAsync(userId, id, idempotencyKey);
                return Ok(result);
            }

            // Otherwise treat as Confirm OCR invoice
            if (body == null || body.Items == null || body.Items.Count == 0)
            {
                return BadRequest(new { error = "Vui lòng cung cấp danh sách mặt hàng (items) cần xác nhận nhập kho" });
            }

            var req = new ConfirmStockInRequest(
                InvoiceId: id,
                Items: body.Items,
                SupplierName: body.SupplierName,
                Note: body.Note,
                SupplierId: body.SupplierId
            );

            var createdResp = await _stockInService.ConfirmStockInAsync(userId, req, idempotencyKey);
            return StatusCode(201, createdResp);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Cancel(int id)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        try
        {
            var result = await _stockInService.CancelStockInAsync(userId, id);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "ManagerOrAccountant")]
    public async Task<IActionResult> DeleteOrReject(int id)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized();
        var userId = int.Parse(userIdClaim.Value);

        try
        {
            // Try deleting draft stock-in first
            await _stockInService.DeleteStockInAsync(userId, id);
            return Ok(new { message = "Đã xóa phiếu nhập nháp thành công" });
        }
        catch (KeyNotFoundException)
        {
            try
            {
                await _stockInService.RejectInvoiceAsync(id, userId);
                return Ok(new { message = "Đã từ chối hóa đơn thành công" });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (BusinessRuleException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}

public record ConfirmStockInRequestDto(List<StockInItemRequest>? Items, int? SupplierId, string? SupplierName, string? Note);
