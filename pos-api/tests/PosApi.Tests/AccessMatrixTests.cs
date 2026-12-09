using System.Security.Claims;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Dto;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class AccessMatrixTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public AccessMatrixTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    private static string FindBaselinePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var csproj = Path.Combine(dir.FullName, "PosApi.Tests.csproj");
            if (File.Exists(csproj))
            {
                return Path.Combine(dir.FullName, "access-matrix.baseline.csv");
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Không tìm thấy thư mục chứa PosApi.Tests.csproj để xác định đường dẫn access-matrix.baseline.csv.");
    }

    [Fact]
    public async Task AccessMatrix_MatchesBaseline()
    {
        using var scope = _factory.Services.CreateScope();
        var endpoints = scope.ServiceProvider.GetRequiredService<EndpointDataSource>();
        var policyProvider = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();

        var routeEndpoints = endpoints.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.OfType<ControllerActionDescriptor>().FirstOrDefault() != null)
            .ToList();

        var matrixRows = new List<(string Method, string Route, string Anonymous, string Cashier, string Manager, string Owner, string Accountant, string Note)>();

        foreach (var ep in routeEndpoints.OrderBy(e => e.RoutePattern.RawText).ThenBy(e => e.Metadata.OfType<HttpMethodMetadata>().FirstOrDefault()?.HttpMethods.FirstOrDefault() ?? "GET"))
        {
            var actionDesc = ep.Metadata.OfType<ControllerActionDescriptor>().FirstOrDefault()!;
            var httpMethod = ep.Metadata.OfType<HttpMethodMetadata>().FirstOrDefault()?.HttpMethods.FirstOrDefault() ?? "GET";
            var rawRoute = ep.RoutePattern.RawText ?? "";

            var route = "/" + rawRoute.TrimStart('/');

            var authorizeData = ep.Metadata.OfType<IAuthorizeData>().ToList();
            var allowAnonymous = ep.Metadata.OfType<IAllowAnonymous>().FirstOrDefault() != null;

            async Task<string> CheckAccessAsync(ClaimsPrincipal principal)
            {
                if (allowAnonymous) return "Y";
                if (!authorizeData.Any()) return "Y";

                var policy = await AuthorizationPolicy.CombineAsync(policyProvider, authorizeData);
                if (policy == null) return "Y";

                var result = await authService.AuthorizeAsync(principal, policy);
                return result.Succeeded ? "Y" : "N";
            }

            var anonPrincipal = new ClaimsPrincipal(new ClaimsIdentity());
            var cashierPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "Cashier") }, "TestAuth"));
            var managerPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim(ClaimTypes.Role, "Manager") }, "TestAuth"));
            var ownerPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "3"), new Claim(ClaimTypes.Role, "Manager") }, "TestAuth"));
            var accountantPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "4"), new Claim(ClaimTypes.Role, "Accountant") }, "TestAuth"));

            var canAnon = await CheckAccessAsync(anonPrincipal);
            var canCashier = await CheckAccessAsync(cashierPrincipal);
            var canManager = await CheckAccessAsync(managerPrincipal);
            var canOwner = await CheckAccessAsync(ownerPrincipal);
            var canAccountant = await CheckAccessAsync(accountantPrincipal);

            string note = "";
            if (route.Contains("stock-take-thresholds") && httpMethod == "PUT")
            {
                note = "owner-check-in-service (SettingsController.cs:98)";
            }

            matrixRows.Add((httpMethod, route, canAnon, canCashier, canManager, canOwner, canAccountant, note));
        }

        Assert.Equal(153, matrixRows.Count);

        var baselinePath = FindBaselinePath();
        bool updateBaseline = Environment.GetEnvironmentVariable("UPDATE_ACCESS_BASELINE") == "1";

        if (updateBaseline)
        {
            var lines = new List<string> { "Method,Route,Anonymous,Cashier,Manager,Owner,Accountant,Note" };
            foreach (var r in matrixRows)
            {
                lines.Add($"{r.Method},{r.Route},{r.Anonymous},{r.Cashier},{r.Manager},{r.Owner},{r.Accountant},{r.Note}");
            }
            File.WriteAllLines(baselinePath, lines);
        }
        else if (!File.Exists(baselinePath))
        {
            Assert.Fail("access-matrix.baseline.csv không tồn tại. Chạy với UPDATE_ACCESS_BASELINE=1 để tạo, rồi commit file này.");
        }

        var rawLines = File.ReadAllLines(baselinePath);
        Assert.NotEmpty(rawLines);
        Assert.Equal("Method,Route,Anonymous,Cashier,Manager,Owner,Accountant,Note", rawLines[0].Trim());

        var seenPairs = new HashSet<(string, string)>();
        for (int lineIdx = 1; lineIdx < rawLines.Length; lineIdx++)
        {
            var line = rawLines[lineIdx];
            var parts = line.Split(',');
            if (parts.Length < 7)
            {
                Assert.Fail($"Dòng {lineIdx + 1} trong baseline CSV không đủ cột.");
            }
            var method = parts[0];
            var route = parts[1];
            if (!seenPairs.Add((method, route)))
            {
                Assert.Fail($"Dòng {lineIdx + 1} trùng lặp (Method, Route): ({method}, {route}).");
            }

            for (int col = 2; col <= 6; col++)
            {
                var val = parts[col];
                if (val != "Y" && val != "N")
                {
                    Assert.Fail($"Dòng {lineIdx + 1} cột {col} có giá trị không hợp lệ '{val}' (chỉ chấp nhận Y hoặc N).");
                }
            }
        }

        var baselineLines = rawLines.Skip(1).ToList();
        Assert.Equal(matrixRows.Count, baselineLines.Count);

        for (int i = 0; i < matrixRows.Count; i++)
        {
            var r = matrixRows[i];
            var parts = baselineLines[i].Split(',');
            Assert.Equal(r.Method, parts[0]);
            Assert.Equal(r.Route, parts[1]);
            Assert.Equal(r.Anonymous, parts[2]);
            Assert.Equal(r.Cashier, parts[3]);
            Assert.Equal(r.Manager, parts[4]);
            Assert.Equal(r.Owner, parts[5]);
            Assert.Equal(r.Accountant, parts[6]);
        }
    }

    [Fact]
    public async Task AccessMatrix_OwnerColumn_IsDocumented()
    {
        // Vì Owner là cờ đọc từ DB trong service (không phải policy), cột Owner luôn bằng Manager trong ma trận hiện tại.
        // Test này khẳng định đúng điều này để nếu sau này Owner được đưa vào policy, test đỏ để người sửa cập nhật cách mô phỏng.
        var baselinePath = FindBaselinePath();
        var rawLines = File.ReadAllLines(baselinePath).Skip(1).ToArray();

        for (int i = 0; i < rawLines.Length; i++)
        {
            var parts = rawLines[i].Split(',');
            var managerVal = parts[4];
            var ownerVal = parts[5];
            Assert.True(managerVal == ownerVal, $"Dòng {i + 2} ({parts[0]} {parts[1]}): Owner ({ownerVal}) khác Manager ({managerVal}). Owner hiện được mô phỏng bằng Manager.");
        }
    }

    [Fact]
    public async Task AccessMatrix_CashierManagerAnonymous_Unchanged()
    {
        var client = _factory.CreateClient();

        var healthResp = await client.GetAsync("/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        var ticketService = _factory.Services.GetRequiredService<ITicketService>();
        var cashierToken = ticketService.IssueAccessToken(new User { Id = 1, Username = "c", Role = UserRole.Cashier });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cashierToken);
        var response = await client.PostAsJsonAsync("/api/v1/supplier-debts/99999/pay", new { amount = 1000m });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AccessMatrix_Policies_AccountantNotInLegacyPolicies()
    {
        using var scope = _factory.Services.CreateScope();
        var policyProvider = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
        var authService = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();

        var anyRolePolicy = await policyProvider.GetPolicyAsync("AnyRole");
        var managerOnlyPolicy = await policyProvider.GetPolicyAsync("ManagerOnly");
        var managerOrAccountantPolicy = await policyProvider.GetPolicyAsync("ManagerOrAccountant");
        var allRolesPolicy = await policyProvider.GetPolicyAsync("AllRoles");

        var cashier = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Cashier") }, "Test"));
        var manager = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Manager") }, "Test"));
        var accountant = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Accountant") }, "Test"));

        Assert.False((await authService.AuthorizeAsync(accountant, anyRolePolicy!)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(accountant, managerOnlyPolicy!)).Succeeded);

        Assert.True((await authService.AuthorizeAsync(accountant, managerOrAccountantPolicy!)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(accountant, allRolesPolicy!)).Succeeded);

        Assert.False((await authService.AuthorizeAsync(cashier, managerOrAccountantPolicy!)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(cashier, allRolesPolicy!)).Succeeded);

        Assert.True((await authService.AuthorizeAsync(manager, anyRolePolicy!)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(manager, managerOnlyPolicy!)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(manager, managerOrAccountantPolicy!)).Succeeded);
        Assert.True((await authService.AuthorizeAsync(manager, allRolesPolicy!)).Succeeded);
    }

    [Fact]
    public async Task Accountant_Cannot_Be_Registered()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Data.AppDbContext>();
        var idsBefore = await db.Users.Select(u => u.Id).ToListAsync();

        var ownerUser = new User
        {
            Username = "owner_reg_" + Guid.NewGuid().ToString("N").Substring(0, 4),
            FullName = "Owner Reg",
            Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            PasswordHash = Hashing.Hash("Password123"),
            Role = UserRole.Manager,
            IsOwner = true
        };
        db.Users.Add(ownerUser);
        await db.SaveChangesAsync();

        try
        {
            var client = _factory.CreateClient();
            var ticketService = _factory.Services.GetRequiredService<ITicketService>();
            var token = ticketService.IssueAccessToken(ownerUser);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            string regUsername = "reg_test_" + Guid.NewGuid().ToString("N").Substring(0, 4);
            var resp = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(regUsername, "Reg Test", regUsername + "@test.com", "Password123"));

            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var authRes = await resp.Content.ReadFromJsonAsync<AuthResponse>();
            Assert.NotNull(authRes);
            Assert.Equal(UserRole.Cashier, authRes.Role);
        }
        finally
        {
            var usersToRemove = await db.Users.Where(u => !idsBefore.Contains(u.Id)).ToListAsync();
            db.Users.RemoveRange(usersToRemove);
            await db.SaveChangesAsync();
            Assert.Equal(idsBefore.Count, await db.Users.CountAsync());
        }
    }

    [Fact]
    public async Task Accountant_Token_RoundTrip()
    {
        var accUser = new User
        {
            Username = "accountant_user",
            FullName = "Accountant",
            Email = "acc_user@test.com",
            PasswordHash = Hashing.Hash("Password123"),
            Role = UserRole.Accountant
        };
        var ticketService = _factory.Services.GetRequiredService<ITicketService>();
        var token = ticketService.IssueAccessToken(accUser);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var meResp = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

        var bankResp = await client.PostAsJsonAsync("/api/v1/bank-transactions/1/match", new { orderId = 1, note = "test" });
        Assert.Equal(HttpStatusCode.Forbidden, bankResp.StatusCode);
    }

    [Fact]
    public async Task Accountant_StockIn_Lifecycle_And_Ownership_Permissions()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();

        // Ensure we have a product and warehouse
        var category = new Category { Name = "Cat " + Guid.NewGuid() };
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var product = new Product { Name = "Prod " + Guid.NewGuid(), Barcode = "BC" + Guid.NewGuid().ToString("N").Substring(0, 6), CategoryId = category.Id, CurrentStock = 0, IsActive = true };
        db.Products.Add(product);
        await db.SaveChangesAsync();

        var warehouse = new Warehouse { Code = "WH" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Test WH", IsDefault = true, IsActive = true };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        var accA = new User { Username = "acc_a_" + Guid.NewGuid().ToString("N").Substring(0, 4), FullName = "Accountant A", Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com", PasswordHash = Hashing.Hash("Password123"), Role = UserRole.Accountant };
        var accB = new User { Username = "acc_b_" + Guid.NewGuid().ToString("N").Substring(0, 4), FullName = "Accountant B", Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com", PasswordHash = Hashing.Hash("Password123"), Role = UserRole.Accountant };
        var mgr = new User { Username = "mgr_" + Guid.NewGuid().ToString("N").Substring(0, 4), FullName = "Manager", Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com", PasswordHash = Hashing.Hash("Password123"), Role = UserRole.Manager };
        var cashier = new User { Username = "cashier_" + Guid.NewGuid().ToString("N").Substring(0, 4), FullName = "Cashier", Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com", PasswordHash = Hashing.Hash("Password123"), Role = UserRole.Cashier };
        db.Users.AddRange(accA, accB, mgr, cashier);
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();

        // 8. Unauthenticated -> 401; Cashier -> 403 on manual stock-in
        var unauthResp = await client.PostAsJsonAsync("/api/v1/stock-ins/manual", new { note = "test" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(cashier));
        var cashierResp = await client.PostAsJsonAsync("/api/v1/stock-ins/manual", new { note = "test" });
        Assert.Equal(HttpStatusCode.Forbidden, cashierResp.StatusCode);

        // 1. Accountant A creates draft -> 201 Created, Status = Draft
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accA));
        var createReq = new StockInCreateRequest(warehouse.Id, null, "Supplier X", "Test Note", new List<StockInItemRequest> { new StockInItemRequest(product.Id, 5, 1000m) });
        var createResp = await client.PostAsJsonAsync("/api/v1/stock-ins/manual", createReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var createdStockIn = await createResp.Content.ReadFromJsonAsync<StockInResponse>();
        Assert.NotNull(createdStockIn);
        Assert.Equal(StockInStatus.Draft, createdStockIn.Status);
        int stockInId = createdStockIn.Id;

        // 2. Accountant A updates draft -> 200 OK
        var updateReq = new StockInUpdateRequest(warehouse.Id, null, "Supplier X Updated", "Updated Note", new List<StockInItemRequest> { new StockInItemRequest(product.Id, 10, 1000m) }, 0m, null, PaymentMethod.Cash);
        var updateResp = await client.PutAsJsonAsync($"/api/v1/stock-ins/{stockInId}", updateReq);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        // 3. Accountant B tries to update or delete A's Draft -> 403 Forbidden
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accB));
        var updateBResp = await client.PutAsJsonAsync($"/api/v1/stock-ins/{stockInId}", updateReq);
        Assert.Equal(HttpStatusCode.Forbidden, updateBResp.StatusCode);

        var deleteBResp = await client.DeleteAsync($"/api/v1/stock-ins/{stockInId}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteBResp.StatusCode);

        // 4. Accountant A tries to Confirm -> 403 Forbidden
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accA));
        var confirmAResp = await client.PostAsync($"/api/v1/stock-ins/{stockInId}/confirm", null);
        Assert.Equal(HttpStatusCode.Forbidden, confirmAResp.StatusCode);

        // 5. Manager Confirms A's draft -> success (200 OK), inventory changed
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(mgr));
        var confirmMgrResp = await client.PostAsync($"/api/v1/stock-ins/{stockInId}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirmMgrResp.StatusCode);

        // 6. After approval, Accountant A tries to update, delete, cancel -> 403 Forbidden for each; GET detail -> 200 OK
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accA));
        var updateConfirmedResp = await client.PutAsJsonAsync($"/api/v1/stock-ins/{stockInId}", updateReq);
        Assert.Equal(HttpStatusCode.Forbidden, updateConfirmedResp.StatusCode);

        var deleteConfirmedResp = await client.DeleteAsync($"/api/v1/stock-ins/{stockInId}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteConfirmedResp.StatusCode);

        var cancelConfirmedResp = await client.PostAsync($"/api/v1/stock-ins/{stockInId}/cancel", null);
        Assert.Equal(HttpStatusCode.Forbidden, cancelConfirmedResp.StatusCode);

        var getDetailResp = await client.GetAsync($"/api/v1/stock-ins/{stockInId}");
        Assert.Equal(HttpStatusCode.OK, getDetailResp.StatusCode);

        // 3a, 3b, 3c: Test Supplier Invoice Items update (PUT /{id}/items)
        var invoice = new SupplierInvoice { ImagePath = "test.jpg", Status = SupplierInvoiceStatus.PendingReview, CreatedBy = accA.Id };
        db.SupplierInvoices.Add(invoice);
        await db.SaveChangesAsync();
        int invoiceId = invoice.Id;

        // 3a. Accountant B updates items of invoice created by Accountant A -> 403
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accB));
        var invoiceItemsReq = new List<StockInItemRequest> { new StockInItemRequest(product.Id, 2, 500m) };
        var invoiceUpdateBResp = await client.PutAsJsonAsync($"/api/v1/stock-ins/{invoiceId}/items", invoiceItemsReq);
        Assert.Equal(HttpStatusCode.Forbidden, invoiceUpdateBResp.StatusCode);

        // 3b. Accountant A updates items of own invoice when PendingReview -> 200
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accA));
        var invoiceUpdateAResp = await client.PutAsJsonAsync($"/api/v1/stock-ins/{invoiceId}/items", invoiceItemsReq);
        Assert.Equal(HttpStatusCode.OK, invoiceUpdateAResp.StatusCode);

        // 3c. After approval/confirmation, Accountant A calls PUT /{id}/items -> 403
        invoice.Status = SupplierInvoiceStatus.Confirmed;
        await db.SaveChangesAsync();
        var invoiceUpdateConfirmedResp = await client.PutAsJsonAsync($"/api/v1/stock-ins/{invoiceId}/items", invoiceItemsReq);
        Assert.Equal(HttpStatusCode.Forbidden, invoiceUpdateConfirmedResp.StatusCode);

        // Test 3a: Manager calls DELETE on a Confirmed stock-in slip -> 400 Bad Request
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(mgr));
        var mgrDeleteConfirmedResp = await client.DeleteAsync($"/api/v1/stock-ins/{stockInId}");
        Assert.Equal(HttpStatusCode.BadRequest, mgrDeleteConfirmedResp.StatusCode);

        // Test from-supplier-invoice workflow & inventory check
        var supplier = new Supplier { Code = "SUP" + Guid.NewGuid().ToString("N").Substring(0, 4), Name = "Sup X", TaxCode = "9876543210", IsActive = true };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        var stockBefore = product.CurrentStock;
        var ocrData = new
        {
            items = new[]
            {
                new { name = product.Name, unit = "cái", qty = 2, unitPrice = 1000m, total = 2000m, taxRate = 0m, isNonGoods = false, productId = product.Id }
            }
        };
        var invForStock = new SupplierInvoice
        {
            ImagePath = "test2.jpg",
            SellerTaxCode = "9876543210",
            SellerName = "Sup X",
            Status = SupplierInvoiceStatus.PendingReview,
            CreatedBy = accA.Id,
            OcrResultJson = System.Text.Json.JsonSerializer.Serialize(ocrData)
        };
        db.SupplierInvoices.Add(invForStock);
        await db.SaveChangesAsync();
        int invForStockId = invForStock.Id;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(accA));
        var createFromInvReq = new CreateStockFromInvoiceRequest(null, "Note from inv", 0m, null, warehouse.Id);
        var createFromInvResp = await client.PostAsJsonAsync($"/api/v1/stock-ins/from-supplier-invoice/{invForStockId}", createFromInvReq);
        Assert.Equal(HttpStatusCode.Created, createFromInvResp.StatusCode);

        var prodCheck = await db.Products.FindAsync(product.Id);
        Assert.Equal(stockBefore, prodCheck!.CurrentStock);
    }

    [Fact]
    public async Task Accountant_Can_Import_EInvoice_Xml()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();

        var acc = new User { Username = "acc_xml_" + Guid.NewGuid().ToString("N").Substring(0, 4), FullName = "Acc XML", Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com", PasswordHash = Hashing.Hash("Password123"), Role = UserRole.Accountant };
        db.Users.Add(acc);
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticketService.IssueAccessToken(acc));

        string sampleXml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<HDon>
  <NDHS>
  <NBan>
    <MST>0101234567</MST>
    <Ten>Công ty TNHH Nhà Cung Cấp Mẫu</Ten>
  </NBan>
  <HDS>
    <KýHiệu>C24TST</KýHiệu>
    <Số>0000001</Số>
    <Ngày>2026-12-09</Ngày>
  </HDS>
  <DSHHDV>
    <HHDV>
      <Tên>Sản phẩm mẫu XML</Tên>
      <ĐVT>cái</ĐVT>
      <SL>10</SL>
      <DG>50000</DG>
      <TS>10</TS>
    </HHDV>
  </DSHHDV>
  </NDHS>
</HDon>";

        using var content = new MultipartFormDataContent();
        var xmlBytes = System.Text.Encoding.UTF8.GetBytes(sampleXml);
        var fileContent = new ByteArrayContent(xmlBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        content.Add(fileContent, "file", "invoice.xml");

        var supplier = new Supplier { Code = "SUP-XML", Name = "Công ty TNHH Nhà Cung Cấp Mẫu", TaxCode = "0101234567", IsActive = true };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        var resp = await client.PostAsync("/api/v1/stock-ins/import-xml", content);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
    }
}
