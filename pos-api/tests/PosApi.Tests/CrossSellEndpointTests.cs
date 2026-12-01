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

public class CrossSellEndpointTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public CrossSellEndpointTests(TestAppFactory factory)
    {
        _factory = factory;
    }

    private string GenerateToken(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User
        {
            Id = new Random().Next(1000, 9999),
            Username = "crosssell_user_" + Guid.NewGuid().ToString("N").Substring(0, 4),
            FullName = "CrossSell Test User",
            Role = role
        };
        return ticketService.IssueAccessToken(user);
    }

    private async Task<User> SeedUserAsync(AppDbContext db)
    {
        var user = new User
        {
            Username = "user_" + Guid.NewGuid().ToString("N").Substring(0, 6),
            Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            FullName = "Test User",
            Role = UserRole.Cashier,
            PasswordHash = "hash"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task DirectServiceTest_Fallback()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var crossSellService = scope.ServiceProvider.GetRequiredService<ICrossSellService>();

        var cat = new Category { Name = "CS Cat Direct" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var p1 = new Product { Name = "Direct P1", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "DIR1" };
        var p2 = new Product { Name = "Direct P2", CategoryId = cat.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "DIR2" };
        db.Products.AddRange(p1, p2);
        await db.SaveChangesAsync();

        var recs = await crossSellService.GetRecommendationsAsync(new[] { p1.Id }, limit: 3);
        Assert.Single(recs);
        Assert.Equal(p2.Id, recs[0].ProductId);
        Assert.Equal("category-fallback", recs[0].Reason);
    }

    [Fact]
    public async Task GetCrossSell_CoPurchaseHistory_ReturnsCoPurchaseRecommendation()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var cat = new Category { Name = "CS Cat A" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var p1 = new Product { Name = "CS Product 1", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "CS1" };
        var p2 = new Product { Name = "CS Product 2", CategoryId = cat.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "CS2" };
        db.Products.AddRange(p1, p2);
        await db.SaveChangesAsync();

        for (int i = 0; i < 3; i++)
        {
            var order = new Order
            {
                Code = "INV-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                CashierId = user.Id,
                Status = OrderStatus.Completed,
                Total = 300m,
                PaymentMethod = PaymentMethod.Cash,
                PaidAmount = 300m,
                Items = new List<OrderItem>
                {
                    new OrderItem { ProductId = p1.Id, Qty = 1, UnitPrice = 100m, Total = 100m },
                    new OrderItem { ProductId = p2.Id, Qty = 1, UnitPrice = 200m, Total = 200m }
                }
            };
            db.Orders.Add(order);
        }
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync($"/api/v1/recommendations/cross-sell?productIds={p1.Id}&limit=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var recs = await response.Content.ReadFromJsonAsync<List<CrossSellRecommendationDto>>();
        Assert.NotNull(recs);
        var rec = Assert.Single(recs, r => r.ProductId == p2.Id);
        Assert.Equal("co-purchase", rec.Reason);
        Assert.NotNull(rec.Confidence);
        Assert.NotNull(rec.PairCount);
    }

    [Fact]
    public async Task GetCrossSell_CancelledOrderOrItem_DoesNotGenerateCoPurchase()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var cat = new Category { Name = "CS Cat B" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var p1 = new Product { Name = "CS Product 3", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "CS3" };
        var p2 = new Product { Name = "CS Product 4", CategoryId = cat.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "CS4" };
        db.Products.AddRange(p1, p2);
        await db.SaveChangesAsync();

        var order = new Order
        {
            Code = "INV-" + Guid.NewGuid().ToString("N").Substring(0, 8),
            CashierId = user.Id,
            Status = OrderStatus.Cancelled,
            Total = 300m,
            PaymentMethod = PaymentMethod.Cash,
            PaidAmount = 300m,
            Items = new List<OrderItem>
            {
                new OrderItem { ProductId = p1.Id, Qty = 1, UnitPrice = 100m, Total = 100m },
                new OrderItem { ProductId = p2.Id, Qty = 1, UnitPrice = 200m, Total = 200m, Cancelled = true }
            }
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync($"/api/v1/recommendations/cross-sell?productIds={p1.Id}&limit=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var recs = await response.Content.ReadFromJsonAsync<List<CrossSellRecommendationDto>>();
        Assert.NotNull(recs);
        Assert.DoesNotContain(recs, r => r.ProductId == p2.Id && r.Reason == "co-purchase");
    }

    [Fact]
    public async Task GetCrossSell_InactiveOrOutOfStock_FilteredOut()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var cat = new Category { Name = "CS Cat C" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var p1 = new Product { Name = "CS Product 5", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "CS5" };
        var p2 = new Product { Name = "CS Product 6 (inactive)", CategoryId = cat.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = false, Barcode = "CS6" };
        var p3 = new Product { Name = "CS Product 7 (outofstock)", CategoryId = cat.Id, RetailPrice = 300m, CurrentStock = 0, IsActive = true, Barcode = "CS7" };
        db.Products.AddRange(p1, p2, p3);
        await db.SaveChangesAsync();

        for (int i = 0; i < 3; i++)
        {
            db.Orders.Add(new Order
            {
                Code = "INV-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                CashierId = user.Id,
                Status = OrderStatus.Completed,
                Total = 600m,
                PaymentMethod = PaymentMethod.Cash,
                PaidAmount = 600m,
                Items = new List<OrderItem>
                {
                    new OrderItem { ProductId = p1.Id, Qty = 1, UnitPrice = 100m, Total = 100m },
                    new OrderItem { ProductId = p2.Id, Qty = 1, UnitPrice = 200m, Total = 200m },
                    new OrderItem { ProductId = p3.Id, Qty = 1, UnitPrice = 300m, Total = 300m }
                }
            });
        }
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync($"/api/v1/recommendations/cross-sell?productIds={p1.Id}&limit=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var recs = await response.Content.ReadFromJsonAsync<List<CrossSellRecommendationDto>>();
        Assert.NotNull(recs);
        Assert.DoesNotContain(recs, r => r.ProductId == p2.Id || r.ProductId == p3.Id);
    }

    [Fact]
    public async Task GetCrossSell_NoCoPurchaseHistory_ReturnsCategoryFallback()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cat = new Category { Name = "CS Cat D" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var p1 = new Product { Name = "CS Product 8", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "CS8" };
        var p2 = new Product { Name = "CS Product 9 (Fallback)", CategoryId = cat.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "CS9" };
        db.Products.AddRange(p1, p2);
        await db.SaveChangesAsync();

        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync($"/api/v1/recommendations/cross-sell?productIds={p1.Id}&limit=3");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Status: {response.StatusCode}, Content: {content}");
        var recs = System.Text.Json.JsonSerializer.Deserialize<List<CrossSellRecommendationDto>>(content, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(recs);
        var rec = Assert.Single(recs, r => r.ProductId == p2.Id);
        Assert.Equal("category-fallback", rec.Reason);
    }

    [Fact]
    public async Task GetCrossSell_InvalidLimitOrProductIds_ReturnsBadRequest()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var resp1 = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=1&limit=6");
        Assert.Equal(HttpStatusCode.BadRequest, resp1.StatusCode);

        var resp2 = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=1&limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, resp2.StatusCode);

        var resp3 = await client.GetAsync("/api/v1/recommendations/cross-sell?limit=3");
        Assert.Equal(HttpStatusCode.BadRequest, resp3.StatusCode);

        var resp4 = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=999999&limit=3");
        Assert.Equal(HttpStatusCode.BadRequest, resp4.StatusCode);
    }

    [Fact]
    public async Task GetCrossSell_Unauthenticated_ReturnsUnauthorized()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=1&limit=3");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
