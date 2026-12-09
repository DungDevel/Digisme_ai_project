using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class StockInLegacyUploadBlockedTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public StockInLegacyUploadBlockedTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    private string GenerateToken(UserRole role, bool isOwner = false, int userId = 999)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User
        {
            Id = userId,
            Username = "testuser_" + Guid.NewGuid().ToString("N").Substring(0, 4),
            FullName = "Test User",
            Role = role,
            IsOwner = isOwner
        };
        return ticketService.IssueAccessToken(user);
    }

    [Fact]
    public async Task UploadInvoice_ManagerRole_Returns501NotImplemented()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        content.Add(fileContent, "file", "test.png");

        var response = await client.PostAsync("/api/v1/stock-ins", content);
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("OCR ảnh chưa được hỗ trợ; dùng import-xml", body);
    }

    [Fact]
    public async Task UploadInvoice_ResponseContainsSpecificErrorMessage()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0xFF, 0xD8, 0xFF });
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        content.Add(fileContent, "file", "test.jpg");

        var response = await client.PostAsync("/api/v1/stock-ins", content);
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("OCR ảnh chưa được hỗ trợ; dùng import-xml", body);
    }

    [Fact]
    public async Task UploadInvoice_DoesNotCreateOrModifySupplierInvoicesAndNoSampleProduct()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var countBefore = await db.SupplierInvoices.CountAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        content.Add(fileContent, "file", "test.png");

        var response = await client.PostAsync("/api/v1/stock-ins", content);
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);

        var countAfter = await db.SupplierInvoices.CountAsync();
        Assert.Equal(countBefore, countAfter);

        var allInvoices = await db.SupplierInvoices.ToListAsync();
        var sampleProductExists = allInvoices.Any(i => i.OcrResultJson != null && i.OcrResultJson.Contains("Sample Product"));
        Assert.False(sampleProductExists);
    }

    [Fact]
    public async Task UploadInvoice_Unauthenticated_ReturnsUnauthorized()
    {
        var client = _factory.CreateClient();

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        content.Add(fileContent, "file", "test.png");

        var response = await client.PostAsync("/api/v1/stock-ins", content);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(UserRole.Cashier, HttpStatusCode.Forbidden)]
    [InlineData(UserRole.Accountant, HttpStatusCode.NotImplemented)]
    public async Task UploadInvoice_RoleBasedAccess(UserRole role, HttpStatusCode expectedStatus)
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        content.Add(fileContent, "file", "test.png");

        var response = await client.PostAsync("/api/v1/stock-ins", content);
        Assert.Equal(expectedStatus, response.StatusCode);
    }
}
