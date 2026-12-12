using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;

namespace PosApi.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ITicketService _tickets;
    private readonly JwtOptions _jwt;

    public AuthController(AppDbContext db, ITicketService tickets, IOptions<JwtOptions> jwt)
    {
        _db = db;
        _tickets = tickets;
        _jwt = jwt.Value;
    }

    [HttpPost("register")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            return BadRequest(new { error = "username, email, password là bắt buộc" });
        if (req.Password.Length < 8)
            return BadRequest(new { error = "Mật khẩu tối thiểu 8 ký tự" });

        if (await _db.Users.AnyAsync(u => u.Username == req.Username))
            return BadRequest(new { error = "Tên đăng nhập đã tồn tại" });
        if (await _db.Users.AnyAsync(u => u.Email == req.Email))
            return BadRequest(new { error = "Email đã được đăng ký" });

        var user = new User
        {
            Username = req.Username,
            FullName = string.IsNullOrWhiteSpace(req.FullName) ? req.Username : req.FullName,
            Email = req.Email,
            PasswordHash = Hashing.Hash(req.Password),
            Role = UserRole.Cashier
        };
        _db.Users.Add(user);

        var currentUserIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        int? currentUserId = int.TryParse(currentUserIdStr, out int cuid) ? cuid : null;
        PosLogService.Write(_db, "USER_CREATED", currentUserId, "User", user.Username, new { user.Username, user.Role });

        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Register), new { }, ToAuthResponse(user));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == req.Username);
        if (user is null || !user.IsActive || user.PasswordHash != Hashing.Hash(req.Password))
        {
            PosLogService.Write(_db, "LOGIN_FAILED", null, "User", req.Username, new { reason = user == null ? "not_found" : (!user.IsActive ? "inactive" : "invalid_password") });
            await _db.SaveChangesAsync();
            return Unauthorized(new { error = "Sai tên đăng nhập hoặc mật khẩu" });
        }

        PosLogService.Write(_db, "LOGIN_SUCCESS", user.Id, "User", user.Id.ToString(), new { user.Username, user.Role });
        await _db.SaveChangesAsync();

        return Ok(ToAuthResponse(user));
    }

    /// <summary>
    /// Phase 0: không có email/SMS gateway — mã reset được trả thẳng về client để demo luồng.
    /// Khi bảo vệ: giải thích có thể thay bằng gửi email (MailKit) hoặc SMS.
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ForgotPasswordResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest req)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == req.Email);

        if (!_jwt.ExposeResetCode)
        {
            const string genericMsg = "Nếu email tồn tại, mã đặt lại đã được tạo.";
            return Ok(new ForgotPasswordResponse(genericMsg, _jwt.ResetCodeMinutes));
        }

        if (user is null)
            return Ok(new ForgotPasswordResponse("000000", _jwt.ResetCodeMinutes));

        var stale = _db.PasswordResetCodes.Where(c => c.UserId == user.Id && c.UsedAt == null).ToList();
        _db.PasswordResetCodes.RemoveRange(stale);

        var (plain, hashedCode) = _tickets.GenerateResetCode();
        _db.PasswordResetCodes.Add(new PasswordResetCode
        {
            UserId = user.Id,
            CodeHash = hashedCode,
            ExpiresAt = DateTime.UtcNow.AddMinutes(_jwt.ResetCodeMinutes)
        });
        await _db.SaveChangesAsync();

        return Ok(new ForgotPasswordResponse(plain, _jwt.ResetCodeMinutes));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Code) || req.NewPassword.Length < 8)
            return BadRequest(new { error = "Code bắt buộc; mật khẩu mới tối thiểu 8 ký tự" });

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == req.Email);
        PasswordResetCode? code = null;
        if (user is not null)
        {
            code = await _db.PasswordResetCodes
                .Where(c => c.UserId == user.Id && c.UsedAt == null && c.ExpiresAt > DateTime.UtcNow)
                .OrderByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync();
        }

        if (user is null || code is null || code.CodeHash != Hashing.Hash(req.Code))
            return BadRequest(new { error = "Mã không hợp lệ hoặc đã hết hạn" });

        user.PasswordHash = Hashing.Hash(req.NewPassword);
        code.UsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return Ok(new { message = "Đổi mật khẩu thành công" });
    }

    [HttpGet("me")]
    [Authorize(Policy = "AllRoles")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult Me()
    {
        var idClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var name = User.Identity?.Name;
        var role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
        return Ok(new { id = idClaim, username = name, fullName = User.FindFirst("full_name")?.Value, role });
    }

    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req)
    {
        var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(userIdStr, out int userId))
            return Unauthorized();

        var user = await _db.Users.FindAsync(userId);
        if (user is null)
            return Unauthorized();

        if (user.PasswordHash != Hashing.Hash(req.CurrentPassword))
            return BadRequest(new { error = "Mật khẩu hiện tại không đúng" });

        if (req.CurrentPassword == req.NewPassword || user.PasswordHash == Hashing.Hash(req.NewPassword))
            return BadRequest(new { error = "Mật khẩu mới phải khác mật khẩu hiện tại" });

        var (valid, error) = PasswordPolicy.Validate(req.NewPassword);
        if (!valid)
            return BadRequest(new { error });

        user.PasswordHash = Hashing.Hash(req.NewPassword);
        await _db.SaveChangesAsync();

        return Ok(new { message = "Đổi mật khẩu thành công" });
    }

    private AuthResponse ToAuthResponse(User user)
    {
        var token = _tickets.IssueAccessToken(user);
        var exp = (long)(DateTime.UtcNow.AddMinutes(_jwt.AccessTokenMinutes) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        return new AuthResponse(token, user.Username, user.FullName, user.Role, exp);
    }
}
