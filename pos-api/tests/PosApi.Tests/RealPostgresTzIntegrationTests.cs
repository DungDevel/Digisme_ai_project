using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class RealPostgresTzIntegrationTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public RealPostgresTzIntegrationTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AllReportAndOrderAndFinanceEndpoints_WithDateString_SucceedsOnRealPostgres()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        // Seed store setting if needed
        if (!await db.StoreSettings.AnyAsync())
        {
            db.StoreSettings.Add(new StoreSetting { Id = 1, StoreName = "Test Store" });
            await db.SaveChangesAsync();
        }

        var client = CreateClientWithRole(UserRole.Manager);

        string[] endpoints = new[]
        {
            "/api/v1/reports/sales?from=2026-10-01&to=2026-10-01",
            "/api/v1/reports/top-products?from=2026-10-01&to=2026-10-01",
            "/api/v1/reports/payment-methods?from=2026-10-01&to=2026-10-01",
            "/api/v1/reports/tax-declaration?from=2026-10-01&to=2026-10-01",
            "/api/v1/reports/advanced-dashboard?from=2026-10-01&to=2026-10-01",
            "/api/v1/reports/slow-moving?from=2026-10-01&to=2026-10-01",
            "/api/v1/reports/cash-flow?from=2026-10-01&to=2026-10-01",
            "/api/v1/orders?fromDate=2026-10-01&toDate=2026-10-01",
            "/api/v1/cash-fund-book/summary?fromDate=2026-10-01&toDate=2026-10-01",
            "/api/v1/cash-fund-book/ledger?fromDate=2026-10-01&toDate=2026-10-01",
            "/api/v1/general-journal?fromDate=2026-10-01&toDate=2026-10-01"
        };

        foreach (var ep in endpoints)
        {
            var response = await client.GetAsync(ep);
            Assert.True(response.IsSuccessStatusCode, $"Endpoint {ep} failed with status {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    private string GenerateToken(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User
        {
            Id = 777,
            Username = "real_pg_mgr",
            FullName = "Real PG Manager",
            Role = role
        };
        return ticketService.IssueAccessToken(user);
    }

    private HttpClient CreateClientWithRole(UserRole role)
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
