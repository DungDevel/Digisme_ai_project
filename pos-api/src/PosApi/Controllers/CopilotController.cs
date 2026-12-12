using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PosApi.Data;
using PosApi.Services;

namespace PosApi.Controllers;

[ApiController]
[Route("api/v1/copilot")]
[Authorize(Policy = "ManagerOrAccountant")]
public class CopilotController : ControllerBase
{
    private readonly ICopilotClient _client;
    private readonly AppDbContext _db;

    public CopilotController(ICopilotClient client, AppDbContext db)
    {
        _client = client;
        _db = db;
    }

    [HttpPost("ask")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Ask([FromBody] CopilotAskRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req?.Question))
            return BadRequest(new { error = "Câu hỏi không được để trống" });

        var userId = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);

        // Log question to PosLogs, truncating to 500 chars max
        string loggedQuestion = req.Question.Length > 500 ? req.Question[..500] : req.Question;
        PosLogService.Write(_db, "COPILOT_ASK", userId, "copilot", null, new { question = loggedQuestion });
        await _db.SaveChangesAsync();

        try
        {
            var result = await _client.AskAsync(req.Question);
            if (result == null)
            {
                return StatusCode(502, new { error = "Không thể kết nối tới dịch vụ AI. Vui lòng thử lại sau." });
            }
            return Ok(result);
        }
        catch (Exception)
        {
            return StatusCode(502, new { error = "Không thể kết nối tới dịch vụ AI. Vui lòng thử lại sau." });
        }
    }
}
