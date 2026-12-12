using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

// A1-2: kiem tra nhanh LightGBM va nhanh quay ve cong thuc he so A1-1.
// Moi san pham: ban 10 don vi trong 28 ngay, ton 0, he so Hot 1.3.
//   Cong thuc cu: ceil(10/28 * days * 1.3) = 2 (days = 3 hoac 4)
//   LightGBM gia lap: tong 7.2 => ceil(7.2 - 0) = 8
public class WeatherRestockForecastTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;

    public WeatherRestockForecastTests(TestAppFactory factory) => _factory = factory;

    private const decimal FormulaQty = 2m;
    private const decimal MlTotal = 7.2m;
    private const decimal MlQty = 8m;

    private sealed class FakeForecastClient : IDemandForecastClient
    {
        private readonly Func<IReadOnlyDictionary<int, decimal>?> _behavior;
        public int Calls { get; private set; }

        public FakeForecastClient(Func<IReadOnlyDictionary<int, decimal>?> behavior) => _behavior = behavior;

        public Task<IReadOnlyDictionary<int, decimal>?> ForecastTotalsAsync(
            IReadOnlyList<WeatherDayForecast> days,
            IReadOnlyList<ProductDemandInput> products,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(_behavior());
        }
    }

    private static string NewTag() => "T" + Guid.NewGuid().ToString("N")[..12];

    // Tao 2 san pham cung nhom hang (cung ban 10 don vi), chay service, tu rollback.
    private async Task<(WeatherInsightResponseDto Result, int[] Ids, FakeForecastClient? Client)> RunAsync(
        int days,
        Func<int[], FakeForecastClient?> clientFactory)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var strategy = db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            var tag = NewTag();

            var setting = await db.StoreSettings.FirstOrDefaultAsync(s => s.Id == 1) ?? db.StoreSettings.Add(new StoreSetting { Id = 1, StoreName = "Test" }).Entity;
            setting.Latitude = 10.76;
            setting.Longitude = 106.66;

            var user = new User
            {
                Username = tag,
                FullName = "Forecast Test",
                Email = tag + "@test.com",
                PasswordHash = Hashing.Hash("password123"),
                Role = UserRole.Manager
            };
            var category = new Category { Name = tag };
            var productA = new Product
            {
                Name = NewTag(), Category = category, Barcode = NewTag(),
                CostPrice = 10000m, RetailPrice = 20000m, CurrentStock = 0m, IsActive = true
            };
            var productB = new Product
            {
                Name = NewTag(), Category = category, Barcode = NewTag(),
                CostPrice = 10000m, RetailPrice = 20000m, CurrentStock = 0m, IsActive = true
            };
            db.Users.Add(user);
            db.Products.AddRange(productA, productB);
            await db.SaveChangesAsync();

            var order = new Order
            {
                Code = tag[..10] + "0",
                CashierId = user.Id,
                Subtotal = 1000m, Total = 1000m, PaidAmount = 1000m,
                Status = OrderStatus.Completed,
                CreatedAt = DateTime.UtcNow.AddDays(-10)
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            foreach (var p in new[] { productA, productB })
            {
                db.OrderItems.Add(new OrderItem
                {
                    OrderId = order.Id, ProductId = p.Id, Qty = 10m,
                    UnitPrice = 1000m, Total = 1000m, Cancelled = false
                });
            }
            await db.SaveChangesAsync();

            // Source rieng de khong dung cache WeatherDailies cua test khac
            var config = new ConfigurationBuilder()
                .AddConfiguration(scope.ServiceProvider.GetRequiredService<IConfiguration>())
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Weather:Provider"] = tag,
                    [$"Weather:CategoryFactors:{tag}:Hot"] = "1.30"
                })
                .Build();

            // Phai bat dau tu "hom nay" theo gio VN (UTC+7), giong cach service tinh
            var localToday = DateTime.UtcNow.AddHours(7).Date;
            var weather = new MockWeatherProvider(Enumerable.Range(0, Math.Max(days, 3))
                .Select(i => new WeatherDayForecast(localToday.AddDays(i), 36m, 25m, 0m, 10m))
                .ToList());

            var ids = new[] { productA.Id, productB.Id };
            var client = clientFactory(ids);

            var service = new WeatherRestockService(db, weather, config, NullLogger<WeatherRestockService>.Instance, client);
            var result = await service.GetWeatherInsightsAsync(days);

            return (result, ids, client);
        });
    }

    private static RestockRecommendationDto Rec(WeatherInsightResponseDto result, int productId) =>
        Assert.Single(result.Recommendations, r => r.ProductId == productId);

    [Fact]
    public async Task Forecast_ClientReturnsNull_FallsBackToFormula()
    {
        var (result, ids, client) = await RunAsync(3, _ => new FakeForecastClient(() => null));

        Assert.Equal(1, client!.Calls);
        foreach (var id in ids)
        {
            var rec = Rec(result, id);
            Assert.Equal(FormulaQty, rec.SuggestedQty);
            Assert.DoesNotContain("LightGBM", rec.Reason);
        }
    }

    [Fact]
    public async Task Forecast_ClientReturnsTotals_UsesMlTotal()
    {
        var (result, ids, client) = await RunAsync(3, ids => new FakeForecastClient(
            () => new Dictionary<int, decimal> { [ids[0]] = MlTotal, [ids[1]] = MlTotal }));

        Assert.Equal(1, client!.Calls);
        foreach (var id in ids)
        {
            var rec = Rec(result, id);
            Assert.Equal(MlQty, rec.SuggestedQty);
            Assert.Contains("LightGBM", rec.Reason);
        }
    }

    [Fact]
    public async Task Forecast_ClientThrows_FallsBackToFormulaWithoutError()
    {
        var (result, ids, client) = await RunAsync(3, _ => new FakeForecastClient(
            () => throw new InvalidOperationException("ai-service down")));

        Assert.Equal(1, client!.Calls);
        foreach (var id in ids)
        {
            var rec = Rec(result, id);
            Assert.Equal(FormulaQty, rec.SuggestedQty);
            Assert.DoesNotContain("LightGBM", rec.Reason);
        }
    }

    [Fact]
    public async Task Forecast_ClientReturnsPartialProducts_MissingOnesUseFormula()
    {
        var (result, ids, _) = await RunAsync(3, ids => new FakeForecastClient(
            () => new Dictionary<int, decimal> { [ids[0]] = MlTotal }));

        var withMl = Rec(result, ids[0]);
        Assert.Equal(MlQty, withMl.SuggestedQty);
        Assert.Contains("LightGBM", withMl.Reason);

        var withoutMl = Rec(result, ids[1]);
        Assert.Equal(FormulaQty, withoutMl.SuggestedQty);
        Assert.DoesNotContain("LightGBM", withoutMl.Reason);
    }

    [Fact]
    public async Task Forecast_DaysFour_ClientNotCalled()
    {
        var (result, ids, client) = await RunAsync(4, ids => new FakeForecastClient(
            () => new Dictionary<int, decimal> { [ids[0]] = MlTotal, [ids[1]] = MlTotal }));

        Assert.Equal(0, client!.Calls);
        foreach (var id in ids)
        {
            var rec = Rec(result, id);
            Assert.Equal(FormulaQty, rec.SuggestedQty);
            Assert.DoesNotContain("LightGBM", rec.Reason);
        }
    }
}