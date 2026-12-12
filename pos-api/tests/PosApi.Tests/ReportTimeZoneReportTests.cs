using System;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;
using Xunit.Abstractions;

namespace PosApi.Tests;

public class ReportTimeZoneReportTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;
    private readonly ITestOutputHelper _output;

    public ReportTimeZoneReportTests(TestAppFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
    }

    [Fact]
    public async Task GetSalesReportAsync_RespectsVnDayBoundaries()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reportService = scope.ServiceProvider.GetRequiredService<IReportService>();
        var strategy = db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var user = new User
            {
                Username = "tz_test_user_" + Guid.NewGuid().ToString("N")[..8],
                FullName = "TZ Test",
                Email = "tz_test_" + Guid.NewGuid().ToString("N")[..8] + "@digisme.local",
                PasswordHash = Hashing.Hash("password123"),
                Role = UserRole.Manager
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var orders = new[]
            {
                new Order { Code = "TZ-01", CashierId = user.Id, Subtotal = 1000m, Total = 1000m, PaidAmount = 1000m, Status = OrderStatus.Completed, CreatedAt = new DateTime(2026, 12, 2, 16, 30, 0, DateTimeKind.Utc) },
                new Order { Code = "TZ-02", CashierId = user.Id, Subtotal = 1000m, Total = 1000m, PaidAmount = 1000m, Status = OrderStatus.Completed, CreatedAt = new DateTime(2026, 12, 2, 16, 59, 59, DateTimeKind.Utc) },
                new Order { Code = "TZ-03", CashierId = user.Id, Subtotal = 1000m, Total = 1000m, PaidAmount = 1000m, Status = OrderStatus.Completed, CreatedAt = new DateTime(2026, 12, 2, 17, 0, 0, DateTimeKind.Utc) },
                new Order { Code = "TZ-04", CashierId = user.Id, Subtotal = 1000m, Total = 1000m, PaidAmount = 1000m, Status = OrderStatus.Completed, CreatedAt = new DateTime(2026, 12, 2, 17, 30, 0, DateTimeKind.Utc) }
            };

            db.Orders.AddRange(orders);
            await db.SaveChangesAsync();

            var dec2 = new DateTime(2026, 12, 2);
            var reportDec2 = await reportService.GetSalesReportAsync(dec2, dec2);

            var dec3 = new DateTime(2026, 12, 3);
            var reportDec3 = await reportService.GetSalesReportAsync(dec3, dec3);

            Assert.Equal(2, reportDec2.TotalOrders);
            Assert.Equal(2, reportDec3.TotalOrders);

            await tx.RollbackAsync();
        });
    }

    [Fact]
    public async Task GetSalesReportEndpoint_WithVnDateRange_ReturnsCorrectOrderCount()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = new User
        {
            Username = "tz_http_user_" + Guid.NewGuid().ToString("N")[..8],
            FullName = "TZ HTTP Test",
            Email = "tz_http_" + Guid.NewGuid().ToString("N")[..8] + "@digisme.local",
            PasswordHash = Hashing.Hash("password123"),
            Role = UserRole.Manager
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // Order at 00:30 VN on 2026-12-03 (which is 2026-12-02 17:30:00 UTC)
        var order = new Order
        {
            Code = "TZ-HTTP-01",
            CashierId = user.Id,
            Subtotal = 150000m,
            Total = 150000m,
            PaidAmount = 150000m,
            Status = OrderStatus.Completed,
            CreatedAt = new DateTime(2026, 12, 2, 17, 30, 0, DateTimeKind.Utc)
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        try
        {
            var client = CreateClientWithRole(UserRole.Manager);
            var response = await client.GetAsync("/api/v1/reports/sales?from=2026-12-03&to=2026-12-03");
            Assert.True(response.IsSuccessStatusCode);

            var json = await response.Content.ReadAsStringAsync();
            _output.WriteLine("API Response JSON: " + json);
            Assert.Contains("\"totalOrders\":1", json);
        }
        finally
        {
            db.Orders.Remove(order);
            db.Users.Remove(user);
            await db.SaveChangesAsync();
        }
    }

    private string GenerateToken(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User
        {
            Id = 998,
            Username = "mgr_report_tz",
            FullName = "Report TZ Manager",
            Role = role
        };
        return ticketService.IssueAccessToken(user);
    }

    private HttpClient CreateClientWithRole(UserRole role)
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(role);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
