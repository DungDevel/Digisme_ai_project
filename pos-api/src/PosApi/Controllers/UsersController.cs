using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;

namespace PosApi.Controllers;

[ApiController]
[Route("api/v1/users")]
[Authorize(Policy = "AdminOnly")]
public class UsersController : ControllerBase
{
    private readonly AppDbContext _db;

    public UsersController(AppDbContext db)
    {
        _db = db;
    }

    private int? GetCurrentUserId()
    {
        var idStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(idStr, out int id) ? id : null;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<UserResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUsers([FromQuery] UserRole? role, [FromQuery] bool? isActive, [FromQuery] string? search)
    {
        var query = _db.Users.AsQueryable();
        if (role.HasValue) query = query.Where(u => u.Role == role.Value);
        if (isActive.HasValue) query = query.Where(u => u.IsActive == isActive.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(u => u.Username.ToLower().Contains(s) || u.FullName.ToLower().Contains(s) || u.Email.ToLower().Contains(s));
        }

        var users = await query.OrderBy(u => u.Id).Select(u => new UserResponse(
            u.Id,
            u.Username,
            u.FullName,
            u.Email,
            u.Role,
            u.IsOwner,
            u.IsActive,
            u.CreatedAt
        )).ToListAsync();

        return Ok(users);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetUser(int id)
    {
        var u = await _db.Users.FindAsync(id);
        if (u == null)
            return NotFound(new { error = "Không tìm thấy người dùng" });

        return Ok(new UserResponse(u.Id, u.Username, u.FullName, u.Email, u.Role, u.IsOwner, u.IsActive, u.CreatedAt));
    }

    [HttpPost]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            return BadRequest(new { error = "username, email, password là bắt buộc" });

        var username = req.Username.Trim();
        var email = req.Email.Trim();

        if (req.Password.Length < 8)
            return BadRequest(new { error = "Mật khẩu tối thiểu 8 ký tự" });

        if (!Enum.IsDefined(typeof(UserRole), req.Role))
            return BadRequest(new { error = "Vai trò (Role) không hợp lệ" });

        if (await _db.Users.AnyAsync(u => u.Username == username))
            return BadRequest(new { error = "Tên đăng nhập đã tồn tại" });

        if (await _db.Users.AnyAsync(u => u.Email == email))
            return BadRequest(new { error = "Email đã được đăng ký" });

        var user = new User
        {
            Username = username,
            FullName = string.IsNullOrWhiteSpace(req.FullName) ? username : req.FullName.Trim(),
            Email = email,
            PasswordHash = Hashing.Hash(req.Password),
            Role = req.Role,
            IsOwner = false,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _db.Users.Add(user);
        PosLogService.Write(_db, "USER_CREATED", GetCurrentUserId(), "User", user.Username, new { user.Username, user.Role });
        await _db.SaveChangesAsync();

        var response = new UserResponse(
            user.Id,
            user.Username,
            user.FullName,
            user.Email,
            user.Role,
            user.IsOwner,
            user.IsActive,
            user.CreatedAt
        );

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateUser(int id, [FromBody] UpdateUserRequest req)
    {
        var targetUser = await _db.Users.FindAsync(id);
        if (targetUser == null)
            return NotFound(new { error = "Không tìm thấy người dùng" });

        int? currentId = GetCurrentUserId();

        // Rule 3: Không cho tự khóa hoặc tự hạ quyền
        if (currentId.HasValue && currentId.Value == id)
        {
            if (req.IsActive.HasValue && !req.IsActive.Value)
                return BadRequest(new { error = "Không được tự khóa tài khoản của chính mình" });
            if (req.Role.HasValue && req.Role.Value != targetUser.Role)
                return BadRequest(new { error = "Không được tự thay đổi vai trò của chính mình" });
        }

        // Rule 3: Không cho mất Admin đang hoạt động cuối cùng
        bool isCurrentlyActiveAdmin = targetUser.IsActive && targetUser.Role == UserRole.Admin;
        bool willBeInactiveOrNonAdmin = (req.IsActive.HasValue && !req.IsActive.Value) || (req.Role.HasValue && req.Role.Value != UserRole.Admin);
        if (isCurrentlyActiveAdmin && willBeInactiveOrNonAdmin)
        {
            int activeAdminCount = await _db.Users.CountAsync(u => u.IsActive && u.Role == UserRole.Admin && u.Id != id);
            if (activeAdminCount == 0)
                return BadRequest(new { error = "Không thể khóa hoặc hạ quyền Admin đang hoạt động cuối cùng của hệ thống" });
        }

        if (!string.IsNullOrWhiteSpace(req.FullName))
            targetUser.FullName = req.FullName.Trim();

        if (!string.IsNullOrWhiteSpace(req.Email))
        {
            var email = req.Email.Trim();
            if (await _db.Users.AnyAsync(u => u.Email == email && u.Id != id))
                return BadRequest(new { error = "Email đã được sử dụng bởi người dùng khác" });
            targetUser.Email = email;
        }

        if (req.Role.HasValue)
        {
            if (!Enum.IsDefined(typeof(UserRole), req.Role.Value))
                return BadRequest(new { error = "Vai trò không hợp lệ" });
            targetUser.Role = req.Role.Value;
        }

        if (req.IsActive.HasValue)
        {
            targetUser.IsActive = req.IsActive.Value;
        }

        PosLogService.Write(_db, "USER_UPDATED", currentId, "User", targetUser.Id.ToString(), new { targetUser.Username, targetUser.Role, targetUser.IsActive });
        await _db.SaveChangesAsync();

        return Ok(new UserResponse(targetUser.Id, targetUser.Username, targetUser.FullName, targetUser.Email, targetUser.Role, targetUser.IsOwner, targetUser.IsActive, targetUser.CreatedAt));
    }

    [HttpPost("{id:int}/reset-password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResetPassword(int id, [FromBody] ResetUserPasswordRequest req)
    {
        var targetUser = await _db.Users.FindAsync(id);
        if (targetUser is null)
            return NotFound(new { error = "Không tìm thấy người dùng" });

        var (valid, error) = PasswordPolicy.Validate(req.NewPassword);
        if (!valid)
            return BadRequest(new { error });

        targetUser.PasswordHash = Hashing.Hash(req.NewPassword);
        PosLogService.Write(_db, "USER_PASSWORD_RESET", GetCurrentUserId(), "User", targetUser.Id.ToString(), new { targetUser.Username });
        await _db.SaveChangesAsync();

        return Ok(new { message = "Đặt lại mật khẩu thành công" });
    }

    [HttpGet("/api/v1/audit-logs")]
    [ProducesResponseType(typeof(PagedAuditLogResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAuditLogs(
        [FromQuery] int? userId,
        [FromQuery] string? action,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 50)
    {
        if (page < 1) page = 1;
        if (limit < 1 || limit > 200) limit = 50;

        var query = _db.PosLogs.AsQueryable();
        if (userId.HasValue) query = query.Where(l => l.UserId == userId.Value);
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(l => l.Action.ToLower() == action.Trim().ToLower());
        if (from.HasValue) query = query.Where(l => l.CreatedAt >= from.Value);
        if (to.HasValue) query = query.Where(l => l.CreatedAt <= to.Value);

        int total = await query.CountAsync();
        int totalPages = (int)Math.Ceiling(total / (double)limit);

        var items = await query
            .OrderByDescending(l => l.CreatedAt)
            .Skip((page - 1) * limit)
            .Take(limit)
            .Select(l => new AuditLogResponse(
                l.Id,
                l.Action,
                l.UserId,
                l.EntityType,
                l.EntityId,
                l.DetailJson,
                l.CreatedAt
            ))
            .ToListAsync();

        return Ok(new PagedAuditLogResponse(page, limit, total, totalPages, items));
    }
}
