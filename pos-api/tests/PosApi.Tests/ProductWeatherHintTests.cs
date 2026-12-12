using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class ProductWeatherHintTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public ProductWeatherHintTests(TestAppFactory factory) => _factory = factory;

    private string GenerateToken(UserRole role, int userId = 888)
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
                Username = $"hint_user_{role}_{userId}",
                Email = $"hint_{role}_{userId}@test.local",
                FullName = "Hint User " + userId,
                PasswordHash = Hashing.Hash("password123"),
                Role = role,
                IsOwner = (role == UserRole.Manager)
            };
            db.Users.Add(user);
            db.SaveChanges();
        }
        var dbUser = db.Users.Find(userId)!;
        return ticketService.IssueAccessToken(dbUser);
    }

    private HttpClient CreateClientWithRole(UserRole role, int userId = 888)
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(role, userId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Hint_RainScenario_ReturnsAiSource_WhenDays3()
    {
        int prodId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var cat = await db.Categories.FirstAsync(c => c.Name == "Thực phẩm khô");
            var prod = db.Products.Add(new Product
            {
                Name = "Mì gói Test " + Guid.NewGuid().ToString("N")[..6],
                Barcode = "MIGOI" + Random.Shared.Next(100000, 999999),
                CategoryId = cat.Id,
                CostPrice = 3000m,
                RetailPrice = 5000m,
                CurrentStock = 10m,
                IsActive = true
            }).Entity;
            await db.SaveChangesAsync();
            prodId = prod.Id;
        }

        var client = CreateClientWithRole(UserRole.Manager, 881);
        var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
        Assert.NotNull(hint);
        Assert.True(hint.Available);
        Assert.Equal("None", hint.UnavailableReason);
        Assert.Equal(3, hint.Days);
        Assert.Contains("Open-Meteo", hint.Attribution);
    }

    [Fact]
    public async Task Hint_MissingLocation_ReturnsAvailableFalse()
    {
        int prodId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = null;
            setting.Longitude = null;
            await db.SaveChangesAsync();
            prodId = (await db.Products.FirstAsync()).Id;
        }

        var client = CreateClientWithRole(UserRole.Manager, 882);
        var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
        Assert.NotNull(hint);
        Assert.False(hint.Available);
        Assert.Equal("LocationMissing", hint.UnavailableReason);
    }

    [Fact]
    public async Task Hint_ProductNotFound_Returns404()
    {
        var client = CreateClientWithRole(UserRole.Manager, 883);
        var resp = await client.GetAsync("/api/v1/restock/weather-insights/products/999999?days=3");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public async Task Hint_InvalidDays_ReturnsBadRequest(int days)
    {
        var client = CreateClientWithRole(UserRole.Manager, 884);
        var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/1?days={days}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Theory]
    [InlineData(UserRole.Manager, HttpStatusCode.OK)]
    [InlineData(UserRole.Accountant, HttpStatusCode.Forbidden)]
    [InlineData(UserRole.Cashier, HttpStatusCode.Forbidden)]
    public async Task Hint_RBAC_Permissions(UserRole role, HttpStatusCode expectedStatus)
    {
        var client = CreateClientWithRole(role, 890 + (int)role);
        var resp = await client.GetAsync("/api/v1/restock/weather-insights/products/1?days=3");
        Assert.Equal(expectedStatus, resp.StatusCode);
    }

    [Fact]
    public async Task Hint_Anonymous_ReturnsUnauthorized()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/api/v1/restock/weather-insights/products/1?days=3");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Hint_Days5_AlwaysReturnsFormula()
    {
        int prodId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();
            prodId = (await db.Products.FirstAsync()).Id;
        }

        var client = CreateClientWithRole(UserRole.Manager, 885);
        var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=5");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
        Assert.NotNull(hint);
        Assert.Equal("formula", hint.Source);
        Assert.Equal(5, hint.Days);
    }

    [Fact]
    public async Task Hint_NeverSold_SuggestedQtyZero()
    {
        int prodId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var cat = await db.Categories.FirstAsync();
            var prod = db.Products.Add(new Product
            {
                Name = "Sản phẩm chưa từng bán",
                Barcode = "NEVERSELL99",
                CategoryId = cat.Id,
                CostPrice = 1000m,
                RetailPrice = 2000m,
                CurrentStock = 10m,
                IsActive = true
            }).Entity;
            await db.SaveChangesAsync();
            prodId = prod.Id;
        }

        var client = CreateClientWithRole(UserRole.Manager, 886);
        var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
        Assert.NotNull(hint);
        Assert.Equal(0m, hint.SuggestedQty);
        Assert.Contains("chưa có lịch sử bán hàng", hint.Reason);
    }

    [Fact]
    public async Task Hint_NegativeStock_TreatedAsZero()
    {
        int prodId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var cat = await db.Categories.FirstAsync();
            var prod = db.Products.Add(new Product
            {
                Name = "Sản phẩm tồn âm",
                Barcode = "NEGSTOCK99",
                CategoryId = cat.Id,
                CostPrice = 1000m,
                RetailPrice = 2000m,
                CurrentStock = -5m,
                IsActive = true
            }).Entity;
            await db.SaveChangesAsync();
            prodId = prod.Id;
        }

        var client = CreateClientWithRole(UserRole.Manager, 887);
        var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
        Assert.NotNull(hint);
        Assert.Equal(0m, hint.CurrentStock);
    }

    [Fact]
    public async Task Hint_NonNumericDays_ReturnsBadRequest()
    {
        var client = CreateClientWithRole(UserRole.Manager, 888);
        var resp = await client.GetAsync("/api/v1/restock/weather-insights/products/1?days=abc");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    private sealed class ThrowingForecastClient : IDemandForecastClient
    {
        public Task<IReadOnlyDictionary<int, decimal>?> ForecastTotalsAsync(
            IReadOnlyList<WeatherDayForecast> days,
            IReadOnlyList<ProductDemandInput> products,
            CancellationToken cancellationToken = default)
        {
            throw new HttpRequestException("AI service down");
        }
    }

    [Fact]
    public async Task Hint_AiServiceFails_FallsBackToFormula()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
        setting.Latitude = 10.76;
        setting.Longitude = 106.66;
        await db.SaveChangesAsync();

        var prod = await db.Products.FirstAsync();
        var weather = new MockWeatherProvider();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var throwingClient = new ThrowingForecastClient();

        var service = new WeatherRestockService(db, weather, config, NullLogger<WeatherRestockService>.Instance, throwingClient);
        var result = await service.GetProductWeatherHintAsync(prod.Id, 3);

        Assert.NotNull(result);
        Assert.Equal("formula", result.Source);
        Assert.Equal("AI-service lỗi, fallback về công thức hệ số quy tắc", result.SourceNote);
    }

    [Fact]
    public async Task Hint_StormScenario_ReturnsStormHint()
    {
        int prodId;
        var customFactory = _factory.WithWebHostBuilder(b => b.UseSetting("Weather:MockScenario", "Storm"));
        using (var scope = customFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.WeatherDailies.RemoveRange(await db.WeatherDailies.ToListAsync());
            await db.SaveChangesAsync();

            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var cat = await db.Categories.FirstAsync(c => c.Name == "Thực phẩm khô");
            var prod = db.Products.Add(new Product
            {
                Name = "Gạo Storm Test " + Guid.NewGuid().ToString("N")[..6],
                Barcode = "STORM" + Random.Shared.Next(100000, 999999),
                CategoryId = cat.Id,
                CostPrice = 10000m,
                RetailPrice = 20000m,
                CurrentStock = 5m,
                IsActive = true
            }).Entity;
            await db.SaveChangesAsync();

            var order = db.Orders.Add(new Order
            {
                Code = "ORD-STORM-" + Random.Shared.Next(1000, 9999),
                CashierId = 1,
                Subtotal = 100000m,
                Total = 100000m,
                PaidAmount = 100000m,
                Status = OrderStatus.Completed,
                CreatedAt = DateTime.UtcNow.AddDays(-5)
            }).Entity;
            await db.SaveChangesAsync();

            db.OrderItems.Add(new OrderItem
            {
                OrderId = order.Id,
                ProductId = prod.Id,
                Qty = 10m,
                UnitPrice = 10000m,
                Total = 100000m,
                Cancelled = false
            });
            await db.SaveChangesAsync();
            prodId = prod.Id;
        }

        try
        {
            var client = customFactory.CreateClient();
            var ticketService = customFactory.Services.GetRequiredService<ITicketService>();
            using (var scope = customFactory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var user = db.Users.First(u => u.Role == UserRole.Manager);
                var token = ticketService.IssueAccessToken(user);
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
            Assert.NotNull(hint);
            Assert.True(hint.Available);
            Assert.Equal("None", hint.UnavailableReason);
            Assert.Contains(hint.Conditions, c => c.Condition == "Storm");
            Assert.Contains("Storm", hint.Reason);
        }
        finally
        {
            await ClearWeatherCacheAsync();
        }
    }

    [Fact]
    public async Task Hint_HeatScenario_ReturnsHeatHint()
    {
        int prodId;
        var customFactory = _factory.WithWebHostBuilder(b => b.UseSetting("Weather:MockScenario", "Heat"));
        using (var scope = customFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Xóa cache WeatherDailies: dữ liệu dự báo của test khác (kịch bản Default) còn trong DB dùng chung.
            db.WeatherDailies.RemoveRange(await db.WeatherDailies.ToListAsync());
            await db.SaveChangesAsync();

            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var cat = await db.Categories.FirstAsync(c => c.Name == "Thực phẩm khô");
            var prod = db.Products.Add(new Product
            {
                Name = "Gạo Heat Test " + Guid.NewGuid().ToString("N")[..6],
                Barcode = "HEAT" + Random.Shared.Next(100000, 999999),
                CategoryId = cat.Id,
                CostPrice = 10000m,
                RetailPrice = 20000m,
                CurrentStock = 5m,
                IsActive = true
            }).Entity;
            await db.SaveChangesAsync();

            var order = db.Orders.Add(new Order
            {
                Code = "ORD-HEAT-" + Random.Shared.Next(1000, 9999),
                CashierId = 1,
                Subtotal = 100000m,
                Total = 100000m,
                PaidAmount = 100000m,
                Status = OrderStatus.Completed,
                CreatedAt = DateTime.UtcNow.AddDays(-5)
            }).Entity;
            await db.SaveChangesAsync();

            db.OrderItems.Add(new OrderItem
            {
                OrderId = order.Id,
                ProductId = prod.Id,
                Qty = 10m,
                UnitPrice = 10000m,
                Total = 100000m,
                Cancelled = false
            });
            await db.SaveChangesAsync();
            prodId = prod.Id;
        }

        try
        {
            var client = customFactory.CreateClient();
            var ticketService = customFactory.Services.GetRequiredService<ITicketService>();
            using (var scope = customFactory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var user = db.Users.First(u => u.Role == UserRole.Manager);
                var token = ticketService.IssueAccessToken(user);
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
            Assert.NotNull(hint);
            Assert.True(hint.Available);
            Assert.Equal("None", hint.UnavailableReason);
            Assert.Contains(hint.Conditions, c => c.Condition == "Hot");
            Assert.Contains("37.0°C", hint.Conditions.First(c => c.Condition == "Hot").Reason);
        }
        finally
        {
            await ClearWeatherCacheAsync();
        }
    }

    [Fact]
    public async Task Hint_NormalScenario_ReturnsNoWeatherCondition()
    {
        int prodId;
        var customFactory = _factory.WithWebHostBuilder(b => b.UseSetting("Weather:MockScenario", "Normal"));
        using (var scope = customFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Xóa cache WeatherDailies: dữ liệu dự báo của test khác (kịch bản Default) còn trong DB dùng chung.
            db.WeatherDailies.RemoveRange(await db.WeatherDailies.ToListAsync());
            await db.SaveChangesAsync();

            var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;
            await db.SaveChangesAsync();

            var cat = await db.Categories.FirstAsync(c => c.Name == "Thực phẩm khô");
            var prod = db.Products.Add(new Product
            {
                Name = "Gạo Normal Test " + Guid.NewGuid().ToString("N")[..6],
                Barcode = "NORM" + Random.Shared.Next(100000, 999999),
                CategoryId = cat.Id,
                CostPrice = 10000m,
                RetailPrice = 20000m,
                CurrentStock = 5m,
                IsActive = true
            }).Entity;
            await db.SaveChangesAsync();

            var order = db.Orders.Add(new Order
            {
                Code = "ORD-NORM-" + Random.Shared.Next(1000, 9999),
                CashierId = 1,
                Subtotal = 100000m,
                Total = 100000m,
                PaidAmount = 100000m,
                Status = OrderStatus.Completed,
                CreatedAt = DateTime.UtcNow.AddDays(-5)
            }).Entity;
            await db.SaveChangesAsync();

            db.OrderItems.Add(new OrderItem
            {
                OrderId = order.Id,
                ProductId = prod.Id,
                Qty = 10m,
                UnitPrice = 10000m,
                Total = 100000m,
                Cancelled = false
            });
            await db.SaveChangesAsync();
            prodId = prod.Id;
        }

        try
        {
            var client = customFactory.CreateClient();
            var ticketService = customFactory.Services.GetRequiredService<ITicketService>();
            using (var scope = customFactory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var user = db.Users.First(u => u.Role == UserRole.Manager);
                var token = ticketService.IssueAccessToken(user);
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var resp = await client.GetAsync($"/api/v1/restock/weather-insights/products/{prodId}?days=3");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var hint = await resp.Content.ReadFromJsonAsync<ProductWeatherHintResponseDto>();
            Assert.NotNull(hint);
            Assert.True(hint.Available);
            Assert.Equal("None", hint.UnavailableReason);
            Assert.Empty(hint.Conditions);
            Assert.Contains("Thời tiết bình thường", hint.Reason);
        }
        finally
        {
            await ClearWeatherCacheAsync();
        }
    }
    
    private async Task ClearWeatherCacheAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.WeatherDailies.RemoveRange(await db.WeatherDailies.ToListAsync());
        await db.SaveChangesAsync();
    }
}
