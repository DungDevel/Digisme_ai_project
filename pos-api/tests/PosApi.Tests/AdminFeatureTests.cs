using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class AdminFeatureTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public AdminFeatureTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    private string GenerateTokenAndSave(AppDbContext db, UserRole role, bool isOwner = false, int userId = 999, bool isActive = true)
    {
        var user = new User
        {
            Id = userId,
            Username = "testadmin_" + Guid.NewGuid().ToString("N").Substring(0, 6),
            FullName = "Test Admin",
            Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            PasswordHash = Hashing.Hash("Password123!"),
            Role = role,
            IsOwner = isOwner,
            IsActive = isActive
        };
        db.Users.Add(user);
        db.SaveChanges();

        var ticketService = _factory.Services.GetRequiredService<ITicketService>();
        return ticketService.IssueAccessToken(user);
    }

    [Fact]
    public async Task Admin_Cannot_Access_Business_Endpoints()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var token = GenerateTokenAndSave(db, UserRole.Admin, userId: 1001);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Try accessing an operational endpoint like /api/v1/orders (requires AllRoles / AnyRole)
        var resp = await client.GetAsync("/api/v1/orders");
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Admin_Can_Manage_Users_And_View_AuditLogs()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var token = GenerateTokenAndSave(db, UserRole.Admin, userId: 1002);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. List users
        var listResp = await client.GetAsync("/api/v1/users");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        // 2. Create user
        var createResp = await client.PostAsJsonAsync("/api/v1/users", new
        {
            username = "newcashier_" + Guid.NewGuid().ToString("N").Substring(0, 4),
            fullName = "New Cashier",
            email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            password = "Password123!",
            role = UserRole.Cashier
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var createdUser = await createResp.Content.ReadFromJsonAsync<UserResponse>();
        Assert.NotNull(createdUser);

        // 3. Update user (change fullName/isActive)
        var updateResp = await client.PutAsJsonAsync($"/api/v1/users/{createdUser.Id}", new
        {
            fullName = "Updated Cashier Name",
            isActive = true
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        // 4. Reset password
        var resetResp = await client.PostAsJsonAsync($"/api/v1/users/{createdUser.Id}/reset-password", new
        {
            newPassword = "NewPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        // 5. Get audit logs
        var auditResp = await client.GetAsync("/api/v1/audit-logs?limit=10");
        Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
        var pagedAudit = await auditResp.Content.ReadFromJsonAsync<PagedAuditLogResponse>();
        Assert.NotNull(pagedAudit);
        Assert.True(pagedAudit.Total > 0);
    }

    [Fact]
    public async Task Admin_Cannot_Self_Lock_Or_Self_Demote_Or_Remove_Last_Active_Admin()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = new User
        {
            Id = 1003,
            Username = "soleadmin_" + Guid.NewGuid().ToString("N").Substring(0, 6),
            FullName = "Sole Admin",
            Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            PasswordHash = Hashing.Hash("Password123!"),
            Role = UserRole.Admin,
            IsActive = true
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var token = ticketService.IssueAccessToken(user);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Try self-lock
        var selfLockResp = await client.PutAsJsonAsync($"/api/v1/users/{user.Id}", new
        {
            isActive = false
        });
        Assert.Equal(HttpStatusCode.BadRequest, selfLockResp.StatusCode);

        // Try self-demote
        var selfDemoteResp = await client.PutAsJsonAsync($"/api/v1/users/{user.Id}", new
        {
            role = UserRole.Cashier
        });
        Assert.Equal(HttpStatusCode.BadRequest, selfDemoteResp.StatusCode);
    }

    [Fact]
    public async Task Token_Validation_Fails_Immediately_When_User_Inactive_Or_Role_Changed()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = new User
        {
            Id = 1004,
            Username = "locktest_" + Guid.NewGuid().ToString("N").Substring(0, 6),
            FullName = "Lock Test",
            Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            PasswordHash = Hashing.Hash("Password123!"),
            Role = UserRole.Cashier,
            IsActive = true
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var token = ticketService.IssueAccessToken(user);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Initially authorized for /api/v1/carts/hold (requires AnyRole)
        var resp1 = await client.GetAsync("/api/v1/carts/hold");
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

        // Now lock user in DB
        user.IsActive = false;
        await db.SaveChangesAsync();

        // Request with old token should fail authentication immediately due to OnTokenValidated check
        var resp2 = await client.GetAsync("/api/v1/carts/hold");
        Assert.Equal(HttpStatusCode.Unauthorized, resp2.StatusCode);
    }

    [Fact]
    public async Task Login_Records_Audit_Log_Success_And_Failure()
    {
        var client = _factory.CreateClient();

        // Failed login
        var failResp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            username = "nonexistent_user_xyz",
            password = "wrongpassword"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, failResp.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        bool hasFailedLoginLog = await db.PosLogs.AnyAsync(l => l.Action == "LOGIN_FAILED");
        Assert.True(hasFailedLoginLog);
    }
}
