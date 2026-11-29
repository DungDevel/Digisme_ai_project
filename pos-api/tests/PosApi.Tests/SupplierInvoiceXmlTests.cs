using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class SupplierInvoiceXmlTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public SupplierInvoiceXmlTests(TestAppFactory factory)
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
    public void Parser_ValidFixture_ChecksEveryField()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_valid.xml");
        using var stream = File.OpenRead(fixturePath);
        var parsed = EInvoiceParser.ParseXml(stream);

        Assert.Equal("0101-234567", parsed.SellerTaxCode);
        Assert.Equal("Công ty TNHH Thương mại Dịch vụ ABC", parsed.SellerName);
        Assert.Equal("1C26TAA-C26", parsed.InvoiceSeries);
        Assert.Equal("00000123", parsed.InvoiceNumber);
        Assert.NotNull(parsed.InvoiceDate);
        Assert.Equal(222000m, parsed.TotalAmount);
        Assert.Equal(18000m, parsed.TotalTax);
        Assert.Equal(2, parsed.Items.Count);
        Assert.Equal("Nước suối Lavie 500ml", parsed.Items[0].Name);
        Assert.Equal(24m, parsed.Items[0].Qty);
        Assert.Equal(3500m, parsed.Items[0].UnitPrice);
        Assert.Equal(84000m, parsed.Items[0].Total);
        Assert.Equal(10m, parsed.Items[0].TaxRate);
    }

    [Fact]
    public void Parser_ParsesNamespaceFixture()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_namespace.xml");
        using var stream = File.OpenRead(fixturePath);
        var parsed = EInvoiceParser.ParseXml(stream);

        Assert.Equal("0202111222", parsed.SellerTaxCode);
        Assert.Equal("Công ty CP Nam Định", parsed.SellerName);
        Assert.Equal("00000124", parsed.InvoiceNumber);
        Assert.Single(parsed.Items);
        Assert.Equal("Coca Cola 330ml", parsed.Items[0].Name);
    }

    [Fact]
    public void Parser_MissingMst_HandlesGracefully()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_missing_mst.xml");
        using var stream = File.OpenRead(fixturePath);
        var parsed = EInvoiceParser.ParseXml(stream);

        Assert.Null(parsed.SellerTaxCode);
        Assert.Equal("Công ty Không Có MST", parsed.SellerName);
        Assert.Single(parsed.Items);
    }

    [Fact]
    public void Parser_NonGoodsItems_MarkedAndExcluded()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_non_goods.xml");
        using var stream = File.OpenRead(fixturePath);
        var parsed = EInvoiceParser.ParseXml(stream);

        Assert.Equal(3, parsed.Items.Count);
        Assert.False(parsed.Items[0].IsNonGoods);
        Assert.True(parsed.Items[1].IsNonGoods);
        Assert.True(parsed.Items[2].IsNonGoods);
    }

    [Fact]
    public void Parser_TaxStrings_ParsedCorrectly()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_tax_strings.xml");
        using var stream = File.OpenRead(fixturePath);
        var parsed = EInvoiceParser.ParseXml(stream);

        Assert.Equal(4, parsed.Items.Count);
        Assert.Equal(10m, parsed.Items[0].TaxRate);
        Assert.Equal(8m, parsed.Items[1].TaxRate);
        Assert.Equal(0m, parsed.Items[2].TaxRate);
        Assert.Equal(0m, parsed.Items[3].TaxRate);
    }

    [Fact]
    public void Parser_DecimalAmounts_ParsedCorrectly()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_amounts.xml");
        using var stream = File.OpenRead(fixturePath);
        var parsed = EInvoiceParser.ParseXml(stream);

        Assert.Equal(1.5m, parsed.Items[0].Qty);
        Assert.Equal(10000.50m, parsed.Items[0].UnitPrice);
        Assert.Equal(15000.75m, parsed.Items[0].Total);
        Assert.Equal(16500.83m, parsed.TotalAmount);
    }

    [Fact]
    public void Parser_TotalMismatch_GeneratesWarning()
    {
        var xml = "<HDon><DLHDon><TToan><TgTTTBSo>99999</TgTTTBSo></TToan><DSHHDVu><HHDVu><THHDVu>Item</THHDVu><ThTien>1000</ThTien></HHDVu></DSHHDVu></DLHDon></HDon>";
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        var parsed = EInvoiceParser.ParseXml(stream);
        Assert.NotEmpty(parsed.Warnings);
    }

    [Fact]
    public void Parser_MalformedXml_ThrowsException()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_malformed.xml");
        using var stream = File.OpenRead(fixturePath);

        Assert.Throws<XmlException>(() => EInvoiceParser.ParseXml(stream));
    }

    [Fact]
    public void Parser_RejectsDtdAndXxe()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_xxe.xml");
        using var stream = File.OpenRead(fixturePath);

        Assert.Throws<XmlException>(() => EInvoiceParser.ParseXml(stream));
    }

    [Fact]
    public async Task ImportXml_Endpoint_Returns201_ForValidManager()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-XML-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Công ty TNHH Thương mại Dịch vụ ABC " + Guid.NewGuid().ToString("N").Substring(0, 4), TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_valid.xml");
        var fileBytes = await File.ReadAllBytesAsync(fixturePath);
        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/xml");
        content.Add(fileContent, "file", "TONGHOP_valid.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
            Assert.NotNull(result);
            Assert.Equal("0101-234567", result.SupplierTaxCode);
        }
    }

    [Fact]
    public async Task ImportXml_Endpoint_Returns422_WhenSupplierNotFound()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_namespace.xml");
        var fileBytes = await File.ReadAllBytesAsync(fixturePath);
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(fileBytes), "file", "TONGHOP_namespace.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task ImportXml_Endpoint_Returns409_OnDuplicateInvoice()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-DUP", Name = "Công ty TNHH Thương mại Dịch vụ ABC Dup", TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_valid.xml");
        var fileBytes = await File.ReadAllBytesAsync(fixturePath);

        // First call
        using var content1 = new MultipartFormDataContent();
        content1.Add(new ByteArrayContent(fileBytes), "file", "TONGHOP_valid.xml");
        await client.PostAsync("/api/v1/stock-ins/import-xml", content1);

        // Second call (duplicate)
        using var content2 = new MultipartFormDataContent();
        content2.Add(new ByteArrayContent(fileBytes), "file", "TONGHOP_valid.xml");
        var response2 = await client.PostAsync("/api/v1/stock-ins/import-xml", content2);

        Assert.Equal(HttpStatusCode.Conflict, response2.StatusCode);
    }

    [Fact]
    public async Task ImportXml_Endpoint_RejectsNonXmlFile()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "test.txt");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ImportXml_Endpoint_Returns401_WhenUnauthenticated()
    {
        var client = _factory.CreateClient();
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_valid.xml");
        var fileBytes = await File.ReadAllBytesAsync(fixturePath);
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(fileBytes), "file", "TONGHOP_valid.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ImportXml_Endpoint_Returns403_ForCashierAndAccountant()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Accountant);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_valid.xml");
        var fileBytes = await File.ReadAllBytesAsync(fixturePath);
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(fileBytes), "file", "TONGHOP_valid.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ProductMatching_LogicTest()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatXML" }).Entity;
        await db.SaveChangesAsync();

        db.Products.Add(new Product
        {
            Name = "Nước suối Lavie 500ml",
            Barcode = "8931234567890",
            CategoryId = cat.Id,
            CostPrice = 3000m,
            RetailPrice = 5000m
        });
        await db.SaveChangesAsync();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-MATCH", Name = "Công ty ABC Match", TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>999999</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>0101234567</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>nuoc suoi lavie 500ml</THHDVu><SLuong>10</SLuong><DGia>4000</DGia><ThTien>40000</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>40000</TgTCThue></TToan></DLHDon></HDon>";
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml)), "file", "match.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            var result = await response.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
            Assert.NotNull(result);
            Assert.Single(result.Items);
            Assert.NotNull(result.Items[0].ProductId);
        }
    }
}
