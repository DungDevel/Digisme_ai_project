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
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();

        var existing = db.Users.Find(userId);
        if (existing == null)
        {
            var user = new User
            {
                Id = userId,
                Username = $"testuser_{role}_{userId}",
                Email = $"user_{role}_{userId}@test.local",
                FullName = "Test User " + userId,
                PasswordHash = Hashing.Hash("password123"),
                Role = role,
                IsOwner = isOwner
            };
            db.Users.Add(user);
            db.SaveChanges();
        }
        else
        {
            existing.Role = role;
            existing.IsOwner = isOwner;
            db.SaveChanges();
        }

        var dbUser = db.Users.Find(userId)!;
        return ticketService.IssueAccessToken(dbUser);
    }

    private string GenerateUniqueInvoiceXml(string invoiceNumber, string taxCode = "0101-234567", decimal total = 92400m, string itemName = "Nước suối Lavie 500ml", string unit = "chai", decimal qty = 24m, decimal price = 3500m)
    {
        return $@"<!-- TONG HOP - CHUA KIEM CHUNG VOI HOA DON THAT -->
<HDon>
  <DLHDon>
    <TTChung>
      <KHMSHDon>1C26TAA</KHMSHDon>
      <KHHDon>C26</KHHDon>
      <SHDon>{invoiceNumber}</SHDon>
      <NLap>2026-11-29</NLap>
    </TTChung>
    <NDHDon>
      <NBan>
        <Ten>Công ty TNHH Thương mại Dịch vụ ABC</Ten>
        <MST>{taxCode}</MST>
      </NBan>
    </NDHDon>
    <DSHHDVu>
      <HHDVu>
        <TChat>1</TChat>
        <STT>1</STT>
        <THHDVu>{itemName}</THHDVu>
        <DVTinh>{unit}</DVTinh>
        <SLuong>{qty}</SLuong>
        <DGia>{price}</DGia>
        <ThTien>{qty * price}</ThTien>
        <TSuat>10%</TSuat>
      </HHDVu>
    </DSHHDVu>
    <TToan>
      <TgTCThue>{qty * price}</TgTCThue>
      <TgTThue>{qty * price * 0.1m}</TgTThue>
      <TgTTTBSo>{total}</TgTTTBSo>
    </TToan>
  </DLHDon>
</HDon>";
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

        var uniqueInvNo = new Random().Next(100000, 999999).ToString();
        var xmlContent = GenerateUniqueInvoiceXml(uniqueInvNo);

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xmlContent));
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/xml");
        content.Add(fileContent, "file", $"inv_{uniqueInvNo}.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
        Assert.NotNull(result);
        Assert.Equal("0101-234567", result.SupplierTaxCode);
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

        var uniqueInvNo = "777888";
        var xmlContent = GenerateUniqueInvoiceXml(uniqueInvNo);

        // First call
        using var content1 = new MultipartFormDataContent();
        content1.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xmlContent)), "file", "dup.xml");
        await client.PostAsync("/api/v1/stock-ins/import-xml", content1);

        // Second call (duplicate)
        using var content2 = new MultipartFormDataContent();
        content2.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xmlContent)), "file", "dup.xml");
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
    public async Task ImportXml_Endpoint_RejectsFileOver5Mb()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var largeBytes = new byte[6 * 1024 * 1024]; // 6 MB
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(largeBytes), "file", "large.xml");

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
    public async Task ImportXml_Endpoint_Returns403_ForCashier()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "einvoice", "TONGHOP_valid.xml");
        var fileBytes = await File.ReadAllBytesAsync(fixturePath);
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(fileBytes), "file", "TONGHOP_valid.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ProductMatching_BarcodeMatch()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatBarcode" }).Entity;
        await db.SaveChangesAsync();

        db.Products.Add(new Product
        {
            Name = "Sản phẩm Barcode Test",
            Barcode = "BARCODE9999",
            CategoryId = cat.Id,
            CostPrice = 1000m,
            RetailPrice = 2000m
        });
        await db.SaveChangesAsync();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-BC", Name = "Công ty ABC BC", TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>BAR123</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>0101234567</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>Sản phẩm Barcode Test</THHDVu><SLuong>5</SLuong><DGia>1500</DGia><ThTien>7500</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>7500</TgTCThue></TToan></DLHDon></HDon>";
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml)), "file", "barcode.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task ProductMatching_NormalizedNameMatch()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatNorm" }).Entity;
        await db.SaveChangesAsync();

        db.Products.Add(new Product
        {
            Name = "Bánh Quy Ô-rê-ô",
            Barcode = "OREO123",
            CategoryId = cat.Id,
            CostPrice = 10000m,
            RetailPrice = 15000m
        });
        await db.SaveChangesAsync();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-NORM", Name = "Công ty ABC Norm", TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>NORM123</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>0101234567</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>   BANH  QUY   OREO   </THHDVu><SLuong>2</SLuong><DGia>11000</DGia><ThTien>22000</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>22000</TgTCThue></TToan></DLHDon></HDon>";
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml)), "file", "norm.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
        Assert.NotNull(result);
        Assert.NotNull(result.Items[0].ProductId);
    }

    [Fact]
    public async Task ProductMatching_NoMatch_ReturnsNullAndReviewRequired()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-NOMATCH", Name = "Công ty ABC NoMatch", TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>NOMATCH1</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>0101234567</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>Sản Phẩm Không Tồn Tại Bất Kỳ Đâu</THHDVu><SLuong>1</SLuong><DGia>9999</DGia><ThTien>9999</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>9999</TgTCThue></TToan></DLHDon></HDon>";
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml)), "file", "nomatch.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
        Assert.NotNull(result);
        Assert.True(result.ReviewRequired);
        Assert.Null(result.Items[0].ProductId);
    }

    [Fact]
    public async Task ProductMatching_MultipleCandidates_ReturnsUpTo3Suggestions()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatSugg" }).Entity;
        await db.SaveChangesAsync();

        db.Products.Add(new Product { Name = "Sữa tươi Vinamilk 1L", Barcode = "S1", CategoryId = cat.Id, CostPrice = 20000m, RetailPrice = 25000m });
        db.Products.Add(new Product { Name = "Sữa chua Vinamilk Hộp", Barcode = "S2", CategoryId = cat.Id, CostPrice = 5000m, RetailPrice = 7000m });
        db.Products.Add(new Product { Name = "Sữa đặc Vinamilk Ông Thọ", Barcode = "S3", CategoryId = cat.Id, CostPrice = 25000m, RetailPrice = 30000m });
        await db.SaveChangesAsync();

        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.TaxCode == "0101-234567");
        if (sup == null)
        {
            db.Suppliers.Add(new Supplier { Code = "NCC-SUG", Name = "Công ty ABC Sug", TaxCode = "0101-234567", IsActive = true });
            await db.SaveChangesAsync();
        }

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>SUG123</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>0101234567</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>Sữa Vinamilk Mới</THHDVu><SLuong>1</SLuong><DGia>10000</DGia><ThTien>10000</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>10000</TgTCThue></TToan></DLHDon></HDon>";
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml)), "file", "sugg.xml");

        var response = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
        Assert.NotNull(result);
        Assert.Null(result.Items[0].ProductId);
        Assert.True(result.Items[0].Suggestions.Count <= 3);
        Assert.NotEmpty(result.Items[0].Suggestions);
    }

    // ── 10 Required Tests for POST /api/v1/stock-ins/from-supplier-invoice/{id} ──

    [Fact]
    public async Task CreateFromSupplierInvoice_Success_WithValidMapping()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "Cat10" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Sản phẩm 10", Barcode = "P10", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-10-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 10", TaxCode = "9999111100", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111100",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999010",
            TotalAmount = 10000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Sản phẩm 10", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(
            new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) },
            "Note 10",
            5000m,
            DateTime.UtcNow.AddDays(30),
            null
        );

        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var stockInResp = await response.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.NotNull(stockInResp);
        Assert.Equal(StockInStatus.Draft, stockInResp.Status);
        Assert.Equal(invoice.Id, stockInResp.SupplierInvoiceId);
        Assert.Single(stockInResp.Items);
        Assert.Equal(prod.Id, stockInResp.Items[0].ProductId);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns400_WhenMissingMapping()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-11-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 11", TaxCode = "9999111111", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111111",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999011",
            TotalAmount = 5000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Hàng Chưa Map", unit = "cái", qty = 5m, unitPrice = 1000m, total = 5000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(null, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns400_WhenProductNotFound()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-12-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 12", TaxCode = "9999111122", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111122",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999012",
            TotalAmount = 5000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Hàng PNF", unit = "cái", qty = 5m, unitPrice = 1000m, total = 5000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(
            new List<InvoiceItemMapping> { new InvoiceItemMapping(0, 888888) },
            null, null, null, null
        );
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns422_WhenSupplierDeletedOrMissing()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111133",
            SellerName = "NCC Mất Tích",
            InvoiceSeries = "1C",
            InvoiceNumber = "999013",
            TotalAmount = 5000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Hàng", unit = "cái", qty = 1m, unitPrice = 5000m, total = 5000m, taxRate = 10m, isNonGoods = false, productId = (int?)1 } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(null, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns409_OnDuplicateCall()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "Cat14" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Sản phẩm 14", Barcode = "P14", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-14-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 14", TaxCode = "9999111144", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111144",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999014",
            TotalAmount = 5000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Sản phẩm 14", unit = "cái", qty = 5m, unitPrice = 1000m, total = 5000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(
            new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) },
            null, null, null, null
        );

        var resp1 = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);

        var resp2 = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Conflict, resp2.StatusCode);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns401_WhenUnauthenticated()
    {
        var client = _factory.CreateClient();
        var req = new CreateStockFromInvoiceRequest(null, null, null, null, null);
        var response = await client.PostAsJsonAsync("/api/v1/stock-ins/from-supplier-invoice/1", req);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns403_ForCashierAndAccountant()
    {
        var client = _factory.CreateClient();

        // Test Cashier
        var tokenCashier = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenCashier);
        var req = new CreateStockFromInvoiceRequest(null, null, null, null, null);
        var respCashier = await client.PostAsJsonAsync("/api/v1/stock-ins/from-supplier-invoice/1", req);
        Assert.Equal(HttpStatusCode.Forbidden, respCashier.StatusCode);

        // Test Accountant
        var tokenAccountant = GenerateToken(UserRole.Accountant);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenAccountant);
        var respAccountant = await client.PostAsJsonAsync("/api/v1/stock-ins/from-supplier-invoice/1", req);
        Assert.Equal(HttpStatusCode.Forbidden, respAccountant.StatusCode);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_ExcludesNonGoodsItems()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "Cat17" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Hàng Thật 17", Barcode = "P17", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-17-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 17", TaxCode = "9999111177", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111177",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999017",
            TotalAmount = 10000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[]
                {
                    new { name = "Hàng Thật 17", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null },
                    new { name = "Chiết khấu", unit = "", qty = 0m, unitPrice = 0m, total = -500m, taxRate = 10m, isNonGoods = true, productId = (int?)null }
                }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(
            new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) },
            null, null, null, null
        );

        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var stockInResp = await response.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.NotNull(stockInResp);
        Assert.Single(stockInResp.Items);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_DraftDoesNotAffectStock()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "Cat18" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Hàng Tồn 18", Barcode = "P18", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m, CurrentStock = 50m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-18-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 18", TaxCode = "9999111188", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var initialStock = prod.CurrentStock;

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111188",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999018",
            TotalAmount = 10000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Hàng Tồn 18", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(
            new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) },
            null, null, null, null
        );

        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var freshProd = await db.Products.FindAsync(prod.Id);
        Assert.Equal(initialStock, freshProd!.CurrentStock);
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_RollsBackOnError()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-19-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company 19", TaxCode = "9999111199", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999111199",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999019",
            TotalAmount = 10000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Hàng Lỗi 19", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(
            new List<InvoiceItemMapping> { new InvoiceItemMapping(0, 888888) },
            null, null, null, null
        );

        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var freshInvoice = await db.SupplierInvoices.FindAsync(invoice.Id);
        Assert.Null(freshInvoice!.StockInId);
        Assert.Equal(SupplierInvoiceStatus.PendingReview, freshInvoice.Status);
    }

    // ── Additional 7 Key Behavior Tests per Prompt ──

    [Fact]
    public async Task CreateFromSupplierInvoice_Warning_WhenUnitDiffers()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatUnit" }).Entity;
        await db.SaveChangesAsync();

        var unit = await db.Units.FirstOrDefaultAsync(u => u.Name == "cái") ?? db.Units.Add(new Unit { Name = "cái" }).Entity;
        await db.SaveChangesAsync();

        var prod = new Product { Name = "Sản phẩm Đơn Vị", Barcode = "UNIT1", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m };
        db.Products.Add(prod);
        await db.SaveChangesAsync();

        db.ProductUnits.Add(new ProductUnit { ProductId = prod.Id, UnitId = unit.Id, ConversionRate = 1m, IsBase = true });
        await db.SaveChangesAsync();

        var sup2 = db.Suppliers.Add(new Supplier { Code = "NCC-UNIT-2", Name = "Công ty Unit 2", TaxCode = "8888999000", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml2 = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>UNIT999</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>8888999000</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>Sản phẩm Đơn Vị</THHDVu><DVTinh>thùng</DVTinh><SLuong>1</SLuong><DGia>10000</DGia><ThTien>10000</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>10000</TgTCThue></TToan></DLHDon></HDon>";

        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml2)), "file", "unit.xml");

        var responseImport = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, responseImport.StatusCode);
        var result = await responseImport.Content.ReadFromJsonAsync<EInvoiceImportResponse>();
        Assert.NotNull(result);

        var req = new CreateStockFromInvoiceRequest(new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) }, null, null, null, null);
        var respCreate = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{result.SupplierInvoiceId}", req);
        Assert.Equal(HttpStatusCode.Created, respCreate.StatusCode);
        var stockInResp = await respCreate.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.NotNull(stockInResp!.Warnings);
        Assert.Contains(stockInResp.Warnings, w => w.Contains("khác đơn vị cơ sở"));
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_NoWarning_WhenUnitMatches()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatUnit2" }).Entity;
        await db.SaveChangesAsync();

        var unit = await db.Units.FirstOrDefaultAsync(u => u.Name == "chai") ?? db.Units.Add(new Unit { Name = "chai" }).Entity;
        await db.SaveChangesAsync();

        var prod = new Product { Name = "Nước suối Lavie 500ml", Barcode = "CHAI1", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m };
        db.Products.Add(prod);
        await db.SaveChangesAsync();

        db.ProductUnits.Add(new ProductUnit { ProductId = prod.Id, UnitId = unit.Id, ConversionRate = 1m, IsBase = true });
        await db.SaveChangesAsync();

        var sup2 = db.Suppliers.Add(new Supplier { Code = "NCC-UNIT-3", Name = "Công ty Unit 3", TaxCode = "7777888999", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var xml = "<HDon><DLHDon><TTChung><KHMSHDon>1C</KHMSHDon><KHHDon>C</KHHDon><SHDon>UNIT002</SHDon><NLap>2026-11-29</NLap></TTChung><NDHDon><NBan><Ten>ABC</Ten><MST>7777888999</MST></NBan></NDHDon><DSHHDVu><HHDVu><THHDVu>Nước suối Lavie 500ml</THHDVu><DVTinh>chai</DVTinh><SLuong>1</SLuong><DGia>3500</DGia><ThTien>3500</ThTien><TSuat>10%</TSuat></HHDVu></DSHHDVu><TToan><TgTCThue>3500</TgTCThue></TToan></DLHDon></HDon>";

        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(xml)), "file", "unit2.xml");

        var responseImport = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, responseImport.StatusCode);
        var result = await responseImport.Content.ReadFromJsonAsync<EInvoiceImportResponse>();

        var req = new CreateStockFromInvoiceRequest(new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) }, null, null, null, null);
        var respCreate = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{result!.SupplierInvoiceId}", req);
        Assert.Equal(HttpStatusCode.Created, respCreate.StatusCode);
        var stockInResp = await respCreate.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.True(stockInResp!.Warnings == null || !stockInResp.Warnings.Any(w => w.Contains("khác đơn vị cơ sở")));
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Warning_WhenTotalDiffersMoreThan1000()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatTol" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Sản phẩm Tol", Barcode = "TOL1", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-TOL", Name = "Công ty Tol", TaxCode = "5554443322", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "5554443322",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "TOL001",
            TotalAmount = 50000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Sản phẩm Tol", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) }, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var stockInResp = await response.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.NotNull(stockInResp!.Warnings);
        Assert.Contains(stockInResp.Warnings, w => w.Contains("lệch so với tổng giá trị phiếu nhập"));
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_NoWarning_WhenTotalDiffersBy1000OrLess()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatTol2" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Sản phẩm Tol2", Barcode = "TOL2", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-TOL2", Name = "Công ty Tol2", TaxCode = "4443332211", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "4443332211",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "TOL002",
            TotalAmount = 10500m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Sản phẩm Tol2", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) }, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var stockInResp = await response.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.True(stockInResp!.Warnings == null || !stockInResp.Warnings.Any(w => w.Contains("lệch so với tổng giá trị phiếu nhập")));
    }

    [Fact]
    public async Task CreateDraft_InvoiceKeepsPendingReview_AndHasStockInId()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatRev" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Prod Rev", Barcode = "REV1", CategoryId = cat.Id, CostPrice = 100m, RetailPrice = 200m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-REV-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company Rev", TaxCode = "1111222333", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "1111222333",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "REV001",
            TotalAmount = 1000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Prod Rev", unit = "c├íi", qty = 10m, unitPrice = 100m, total = 1000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) }, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var freshInvoice = await db.SupplierInvoices.FindAsync(invoice.Id);
        await db.Entry(freshInvoice!).ReloadAsync();
        Assert.Equal(SupplierInvoiceStatus.PendingReview, freshInvoice!.Status);
        Assert.NotNull(freshInvoice.StockInId);
    }

    [Fact]
    public async Task ConfirmStockIn_SetsInvoiceConfirmed()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatConf" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Prod Conf", Barcode = "CONF1", CategoryId = cat.Id, CostPrice = 100m, RetailPrice = 200m, CurrentStock = 10m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-CONF-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company Conf", TaxCode = "2222333444", IsActive = true }).Entity;
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault && w.IsActive) ?? db.Warehouses.Add(new Warehouse { Code = "WH-CONF", Name = "Wh Conf", IsDefault = true, IsActive = true }).Entity;
        await db.SaveChangesAsync();

        db.WarehouseStocks.Add(new WarehouseStock { WarehouseId = wh.Id, ProductId = prod.Id, Stock = 10m });
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "2222333444",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "CONF001",
            TotalAmount = 1000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Prod Conf", unit = "c├íi", qty = 10m, unitPrice = 100m, total = 1000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var stockIn = new StockIn
        {
            Code = "PHNK-CONF-01",
            WarehouseId = wh.Id,
            SupplierId = sup.Id,
            SupplierName = sup.Name,
            SupplierInvoiceId = invoice.Id,
            Status = StockInStatus.Draft,
            Total = 1000m,
            CreatedBy = 1,
            Items = new List<StockInItem> { new StockInItem { ProductId = prod.Id, Qty = 10m, UnitCost = 100m, Total = 1000m } }
        };
        db.StockIns.Add(stockIn);
        await db.SaveChangesAsync();

        invoice.StockInId = stockIn.Id;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/{stockIn.Id}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var freshInvoice = await db.SupplierInvoices.FindAsync(invoice.Id);
        await db.Entry(freshInvoice!).ReloadAsync();
        Assert.Equal(SupplierInvoiceStatus.Confirmed, freshInvoice!.Status);
    }

    [Fact]
    public async Task CancelStockIn_ResetsInvoiceToPendingReview_AndClearsStockInId()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatCancel" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Prod Cancel", Barcode = "CANC1", CategoryId = cat.Id, CostPrice = 100m, RetailPrice = 200m, CurrentStock = 10m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-CANC-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company Cancel", TaxCode = "3333444555", IsActive = true }).Entity;
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault && w.IsActive) ?? db.Warehouses.Add(new Warehouse { Code = "WH-CANC", Name = "Wh Canc", IsDefault = true, IsActive = true }).Entity;
        await db.SaveChangesAsync();

        db.WarehouseStocks.Add(new WarehouseStock { WarehouseId = wh.Id, ProductId = prod.Id, Stock = 10m });
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "3333444555",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "CANC001",
            TotalAmount = 1000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Prod Cancel", unit = "c├íi", qty = 10m, unitPrice = 100m, total = 1000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var stockIn = new StockIn
        {
            Code = "PHNK-CANC-01",
            WarehouseId = wh.Id,
            SupplierId = sup.Id,
            SupplierName = sup.Name,
            SupplierInvoiceId = invoice.Id,
            Status = StockInStatus.Confirmed,
            Total = 1000m,
            CreatedBy = 1,
            Items = new List<StockInItem> { new StockInItem { ProductId = prod.Id, Qty = 10m, UnitCost = 100m, Total = 1000m } }
        };
        db.StockIns.Add(stockIn);
        await db.SaveChangesAsync();

        invoice.StockInId = stockIn.Id;
        await db.SaveChangesAsync();

        var stockInService = scope.ServiceProvider.GetRequiredService<IStockInService>();
        await stockInService.CancelStockInAsync(1, stockIn.Id);

        var freshInvoice = await db.SupplierInvoices.FindAsync(invoice.Id);
        Assert.Equal(SupplierInvoiceStatus.PendingReview, freshInvoice!.Status);
        Assert.Null(freshInvoice.StockInId);
    }

    [Fact]
    public async Task DeleteStockIn_ResetsInvoiceToPendingReview_AndClearsStockInId()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatDel" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Prod Del", Barcode = "DEL1", CategoryId = cat.Id, CostPrice = 100m, RetailPrice = 200m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-DEL-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company Del", TaxCode = "4444556677", IsActive = true }).Entity;
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault && w.IsActive) ?? db.Warehouses.Add(new Warehouse { Code = "WH-DEL", Name = "Wh Del", IsDefault = true, IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "4444556677",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "DEL001",
            TotalAmount = 1000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Prod Del", unit = "c├íi", qty = 10m, unitPrice = 100m, total = 1000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var stockIn = new StockIn
        {
            Code = "PHNK-DEL-01",
            WarehouseId = wh.Id,
            SupplierId = sup.Id,
            SupplierName = sup.Name,
            SupplierInvoiceId = invoice.Id,
            Status = StockInStatus.Draft,
            Total = 1000m,
            CreatedBy = 1,
            Items = new List<StockInItem> { new StockInItem { ProductId = prod.Id, Qty = 10m, UnitCost = 100m, Total = 1000m } }
        };
        db.StockIns.Add(stockIn);
        await db.SaveChangesAsync();

        invoice.StockInId = stockIn.Id;
        await db.SaveChangesAsync();

        var stockInService = scope.ServiceProvider.GetRequiredService<IStockInService>();
        await stockInService.DeleteStockInAsync(1, stockIn.Id);

        var freshInvoice = await db.SupplierInvoices.FindAsync(invoice.Id);
        Assert.Equal(SupplierInvoiceStatus.PendingReview, freshInvoice!.Status);
        Assert.Null(freshInvoice.StockInId);
    }

    [Fact]
    public async Task RejectInvoice_BlockedWhenLinkedToStockIn()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatRej" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Prod Rej", Barcode = "REJ1", CategoryId = cat.Id, CostPrice = 100m, RetailPrice = 200m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-REJ-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company Rej", TaxCode = "5556667788", IsActive = true }).Entity;
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault && w.IsActive) ?? db.Warehouses.Add(new Warehouse { Code = "WH-REJ", Name = "Wh Rej", IsDefault = true, IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "5556667788",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "REJ001",
            TotalAmount = 1000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Prod Rej", unit = "c├íi", qty = 10m, unitPrice = 100m, total = 1000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var stockIn = new StockIn
        {
            Code = "PHNK-REJ-01",
            WarehouseId = wh.Id,
            SupplierId = sup.Id,
            SupplierName = sup.Name,
            SupplierInvoiceId = invoice.Id,
            Status = StockInStatus.Draft,
            Total = 1000m,
            CreatedBy = 1,
            Items = new List<StockInItem> { new StockInItem { ProductId = prod.Id, Qty = 10m, UnitCost = 100m, Total = 1000m } }
        };
        db.StockIns.Add(stockIn);
        await db.SaveChangesAsync();

        invoice.StockInId = stockIn.Id;
        await db.SaveChangesAsync();

        var stockInService = scope.ServiceProvider.GetRequiredService<IStockInService>();
        await Assert.ThrowsAsync<BusinessRuleException>(() => stockInService.RejectInvoiceAsync(invoice.Id));
    }

    [Fact]
    public async Task RejectInvoice_SuccessWhenPendingReview()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "6667778899",
            SellerName = "Company Clean",
            InvoiceSeries = "1C",
            InvoiceNumber = "CLN001",
            TotalAmount = 1000m,
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var stockInService = scope.ServiceProvider.GetRequiredService<IStockInService>();
        await stockInService.RejectInvoiceAsync(invoice.Id);

        var freshInvoice = await db.SupplierInvoices.FindAsync(invoice.Id);
        Assert.Equal(SupplierInvoiceStatus.Rejected, freshInvoice!.Status);
    }

    [Fact]
    public async Task RejectInvoice_BlockedWhenAlreadyConfirmed()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "7778889900",
            SellerName = "Company Confirmed",
            InvoiceSeries = "1C",
            InvoiceNumber = "CONF002",
            TotalAmount = 1000m,
            Status = SupplierInvoiceStatus.Confirmed,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var stockInService = scope.ServiceProvider.GetRequiredService<IStockInService>();
        await Assert.ThrowsAsync<BusinessRuleException>(() => stockInService.RejectInvoiceAsync(invoice.Id));
    }


    [Fact]
    public async Task CreateFromSupplierInvoice_NoWarning_WhenTotalDiffersByExactly1000()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = await db.Categories.FirstOrDefaultAsync() ?? db.Categories.Add(new Category { Name = "CatTol3" }).Entity;
        await db.SaveChangesAsync();

        var prod = db.Products.Add(new Product { Name = "Sản phẩm Tol3", Barcode = "TOL3", CategoryId = cat.Id, CostPrice = 1000m, RetailPrice = 2000m }).Entity;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-TOL3", Name = "Công ty Tol3", TaxCode = "4443332233", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "4443332233",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "TOL003",
            TotalAmount = 11000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Sản phẩm Tol3", unit = "cái", qty = 10m, unitPrice = 1000m, total = 10000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = 1
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Manager, isOwner: true);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(new List<InvoiceItemMapping> { new InvoiceItemMapping(0, prod.Id) }, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var stockInResp = await response.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.True(stockInResp!.Warnings == null || !stockInResp.Warnings.Any(w => w.Contains("lệch so với tổng giá trị phiếu nhập")));
    }

    [Fact]
    public async Task CreateFromSupplierInvoice_Returns403_ForAccountant_WhenInvoiceNotPendingReview()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        int accountantId = 994;
        var sup = db.Suppliers.Add(new Supplier { Code = "NCC-ACC-" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Company Acc", TaxCode = "9999999999", IsActive = true }).Entity;
        await db.SaveChangesAsync();

        var invoice = db.SupplierInvoices.Add(new SupplierInvoice
        {
            ImagePath = "test.xml",
            SellerTaxCode = "9999999999",
            SellerName = sup.Name,
            InvoiceSeries = "1C",
            InvoiceNumber = "999099",
            TotalAmount = 5000m,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                items = new[] { new { name = "Item", unit = "cái", qty = 1m, unitPrice = 5000m, total = 5000m, taxRate = 10m, isNonGoods = false, productId = (int?)null } }
            }),
            Status = SupplierInvoiceStatus.Confirmed, // Not PendingReview
            CreatedBy = accountantId
        }).Entity;
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Accountant, isOwner: false, userId: accountantId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var req = new CreateStockFromInvoiceRequest(null, null, null, null, null);
        var response = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invoice.Id}", req);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
