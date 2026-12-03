using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

// Moi test chay trong mot transaction khong commit: du lieu tu rollback, khong anh huong test khac.
// Don goc: 10 san pham, 3 ngay, he so 1.3 => ceil(10/28*3*1.3) = 2.
// Neu tinh nham them 100 san pham => 16.
public class WeatherRestockFilterTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public WeatherRestockFilterTests(TestAppFactory factory) => _factory = factory;

    private record Line(double DaysAgo, decimal Qty, OrderStatus Status = OrderStatus.Completed, bool Cancelled = false);

    private async Task<RestockRecommendationDto> RunAsync(params Line[] lines)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
        await using var tx = await db.Database.BeginTransactionAsync();

        var tag = "T" + Guid.NewGuid().ToString("N")[..12];

        var setting = await db.StoreSettings.FirstAsync(s => s.Id == 1);
        setting.Latitude = 10.76;
        setting.Longitude = 106.66;

        var user = new User
        {
            Username = tag,
            FullName = "Filter Test",
            Email = tag + "@test.com",
            PasswordHash = Hashing.Hash("password123"),
            Role = UserRole.Manager
        };
        var category = new Category { Name = tag };
        var product = new Product
        {
            Name = tag,
            Category = category,
            Barcode = tag,
            CostPrice = 10000m,
            RetailPrice = 20000m,
            CurrentStock = 0m,
            IsActive = true
        };
        db.Users.Add(user);
        db.Products.Add(product);
        await db.SaveChangesAsync();

        var index = 0;
        foreach (var line in lines)
        {
            var order = new Order
            {
                Code = tag[..10] + index++,
                CashierId = user.Id,
                Subtotal = 1000m,
                Total = 1000m,
                PaidAmount = 1000m,
                Status = line.Status,
                CreatedAt = DateTime.UtcNow.AddDays(-line.DaysAgo)
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            db.OrderItems.Add(new OrderItem
            {
                OrderId = order.Id,
                ProductId = product.Id,
                Qty = line.Qty,
                UnitPrice = 1000m,
                Total = 1000m,
                Cancelled = line.Cancelled
            });
            await db.SaveChangesAsync();
        }

        // Source rieng de khong dung cache WeatherDailies cua test khac
        var config = new ConfigurationBuilder()
            .AddConfiguration(scope.ServiceProvider.GetRequiredService<IConfiguration>())
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Weather:Provider"] = tag,
                [$"Weather:CategoryFactors:{tag}:Hot"] = "1.30"
            })
            .Build();

        var today = DateTime.UtcNow.Date;
        var weather = new MockWeatherProvider(Enumerable.Range(0, 3)
            .Select(i => new WeatherDayForecast(today.AddDays(i), 36m, 25m, 0m, 10m))
            .ToList());

        var service = new WeatherRestockService(db, weather, config, NullLogger<WeatherRestockService>.Instance);
        var result = await service.GetWeatherInsightsAsync(3);

        return Assert.Single(result.Recommendations, r => r.ProductId == product.Id);
        });
    }

    [Fact]
    public async Task Window_IncludesDay27AndHalf_ExcludesDay28AndHalf()
    {
        var rec = await RunAsync(new Line(27.5, 10m), new Line(28.5, 100m));
        Assert.Equal(2m, rec.SuggestedQty);
    }

    [Theory]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Held)]
    [InlineData(OrderStatus.Pending)]
    public async Task Sales_IgnoreExcludedOrderStatus(OrderStatus status)
    {
        var rec = await RunAsync(new Line(10, 10m), new Line(5, 100m, status));
        Assert.Equal(2m, rec.SuggestedQty);
    }

    [Fact]
    public async Task Sales_IgnoreCancelledOrderItem()
    {
        var rec = await RunAsync(new Line(10, 10m), new Line(5, 100m, Cancelled: true));
        Assert.Equal(2m, rec.SuggestedQty);
    }

    [Fact]
    public async Task Sales_CountPartiallyReturnedOrder()
    {
        var rec = await RunAsync(new Line(10, 10m, OrderStatus.PartiallyReturned));
        Assert.Equal(2m, rec.SuggestedQty);
    }

    [Fact]
    public async Task CategoryFactor_ParsesSameUnderVietnameseCulture()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("vi-VN");
            var rec = await RunAsync(new Line(10, 10m));
            Assert.Equal(1.30m, rec.Coefficient);
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }
}
