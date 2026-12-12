using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;
using Moq;

namespace PosApi.Tests;

public class CopilotControllerTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public CopilotControllerTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    private string GenerateToken(UserRole role, int id = 900)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User { Id = id, Username = $"user_{id}", FullName = "Test", Role = role };
        return ticketService.IssueAccessToken(user);
    }

    [Theory]
    [InlineData(UserRole.Manager, HttpStatusCode.OK)]
    [InlineData(UserRole.Accountant, HttpStatusCode.OK)]
    [InlineData(UserRole.Cashier, HttpStatusCode.Forbidden)]
    [InlineData(UserRole.Admin, HttpStatusCode.Forbidden)]
    public async Task CopilotAsk_RoleAuthorization(UserRole role, HttpStatusCode expectedStatus)
    {
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var mockClient = new Mock<ICopilotClient>();
                mockClient.Setup(c => c.AskAsync(It.IsAny<string>(), default))
                          .ReturnsAsync(new { answer = "test answer", data = new object[0] });
                services.AddScoped(_ => mockClient.Object);
            });
        }).CreateClient();

        var token = GenerateToken(role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var res = await client.PostAsJsonAsync("/api/v1/copilot/ask", new { question = "Doanh thu hôm nay" });
        Assert.Equal(expectedStatus, res.StatusCode);
    }

    [Fact]
    public async Task CopilotAsk_NoToken_ReturnsUnauthorized()
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/copilot/ask", new { question = "Doanh thu hôm nay" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task CopilotAsk_QuestionTruncatedInPosLogs_WhenExceeds500Chars()
    {
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var mockClient = new Mock<ICopilotClient>();
                mockClient.Setup(c => c.AskAsync(It.IsAny<string>(), default))
                          .ReturnsAsync(new { answer = "test answer" });
                services.AddScoped(_ => mockClient.Object);
            });
        }).CreateClient();

        var token = GenerateToken(UserRole.Manager, 905);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        string longQuestion = new string('A', 600);
        await client.PostAsJsonAsync("/api/v1/copilot/ask", new { question = longQuestion });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var log = await db.PosLogs.OrderByDescending(l => l.Id).FirstOrDefaultAsync(l => l.Action == "COPILOT_ASK");
        Assert.NotNull(log);
        Assert.NotNull(log.DetailJson);
        Assert.True(log.DetailJson.Length <= 700);
    }

    [Fact]
    public async Task CopilotAsk_AiServiceError_Returns502()
    {
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var mockClient = new Mock<ICopilotClient>();
                mockClient.Setup(c => c.AskAsync(It.IsAny<string>(), default))
                          .ReturnsAsync((object?)null);
                services.AddScoped(_ => mockClient.Object);
            });
        }).CreateClient();

        var token = GenerateToken(UserRole.Manager, 906);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var res = await client.PostAsJsonAsync("/api/v1/copilot/ask", new { question = "Doanh thu hôm nay" });
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
    }
}
