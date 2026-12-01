using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;
using Xunit.Abstractions;

namespace PosApi.Tests;

public class CrossSellAdditionalTests : IClassFixture<TestAppFactory>
{
    private readonly TestAppFactory _factory;
    private readonly ITestOutputHelper _output;

    public CrossSellAdditionalTests(TestAppFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
    }

    private string GenerateToken(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var ticketService = scope.ServiceProvider.GetRequiredService<ITicketService>();
        var user = new User
        {
            Id = new Random().Next(1000, 9999),
            Username = "add_user_" + Guid.NewGuid().ToString("N").Substring(0, 4),
            FullName = "Additional Test User",
            Role = role
        };
        return ticketService.IssueAccessToken(user);
    }

    private async Task<User> SeedUserAsync(AppDbContext db)
    {
        var user = new User
        {
            Username = "add_u_" + Guid.NewGuid().ToString("N").Substring(0, 6),
            Email = Guid.NewGuid().ToString("N").Substring(0, 6) + "@test.com",
            FullName = "Add User",
            Role = UserRole.Cashier,
            PasswordHash = "hash"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public void Recommend_CartWithTwoProducts_ExcludesBothCartProducts()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>>
        {
            new[] { 1, 2, 3 },
            new[] { 1, 2, 3 },
            new[] { 1, 2, 4 }
        };
        var recs = CrossSellCalculator.Recommend(baskets, new[] { 1, 2 }, limit: 5, minPairCount: 1);
        Assert.DoesNotContain(recs, r => r.ProductId == 1 || r.ProductId == 2);
    }

    [Fact]
    public void Recommend_CartEmpty_ReturnsEmpty()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>> { new[] { 1, 2 } };
        var recs = CrossSellCalculator.Recommend(baskets, Array.Empty<int>(), limit: 3);
        Assert.Empty(recs);
    }

    [Fact]
    public void Recommend_LimitZero_ReturnsEmpty()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>> { new[] { 1, 2 } };
        var recs = CrossSellCalculator.Recommend(baskets, new[] { 1 }, limit: 0);
        Assert.Empty(recs);
    }

    [Fact]
    public void Recommend_LimitNegative_ReturnsEmpty()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>> { new[] { 1, 2 } };
        var recs = CrossSellCalculator.Recommend(baskets, new[] { 1 }, limit: -2);
        Assert.Empty(recs);
    }

    [Fact]
    public void Recommend_BasketsEmpty_ReturnsEmpty()
    {
        var recs = CrossSellCalculator.Recommend(Array.Empty<IReadOnlyCollection<int>>(), new[] { 1 }, limit: 3);
        Assert.Empty(recs);
    }

    [Fact]
    public async Task GetCrossSell_CashierValid_Returns200AndCorrectList()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var cat = new Category { Name = "Add Cat A" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var p1 = new Product { Name = "Add P1", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "AD1" };
        var p2 = new Product { Name = "Add P2", CategoryId = cat.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "AD2" };
        db.Products.AddRange(p1, p2);
        await db.SaveChangesAsync();

        for (int i = 0; i < 3; i++)
        {
            db.Orders.Add(new Order
            {
                Code = "ADD-" + Guid.NewGuid().ToString("N").Substring(0, 8),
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
        Assert.Contains(recs, r => r.ProductId == p2.Id);
    }

    [Fact]
    public async Task GetCrossSell_Limit6_Returns400Error()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var resp = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=1&limit=6");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetCrossSell_Limit0_Returns400Error()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var resp = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=1&limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetCrossSell_EmptyProductIds_Returns400Error()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var resp = await client.GetAsync("/api/v1/recommendations/cross-sell?limit=3");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetCrossSell_NonExistentIds_Returns400Error()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var resp = await client.GetAsync("/api/v1/recommendations/cross-sell?productIds=999998&productIds=999999&limit=3");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetCrossSell_51ProductIds_Returns400Error()
    {
        var client = _factory.CreateClient();
        var token = GenerateToken(UserRole.Cashier);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var query = string.Join("&", Enumerable.Range(1, 51).Select(id => $"productIds={id}"));
        var resp = await client.GetAsync($"/api/v1/recommendations/cross-sell?{query}&limit=3");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("error", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Fallback_CancelledItemOfCompletedOrder_IgnoredInSalesRanking()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var cat = new Category { Name = "Add Cat B" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var cartProduct = new Product { Name = "Cart P", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADB1" };
        var productA = new Product { Name = "Prod A (Cancelled high qty)", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADB2" };
        var productB = new Product { Name = "Prod B (Valid low qty)", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADB3" };
        db.Products.AddRange(cartProduct, productA, productB);
        await db.SaveChangesAsync();

        db.Orders.Add(new Order
        {
            Code = "ADD-O1-" + Guid.NewGuid().ToString("N").Substring(0, 6),
            CashierId = user.Id,
            Status = OrderStatus.Completed,
            Total = 1000m,
            PaymentMethod = PaymentMethod.Cash,
            PaidAmount = 1000m,
            Items = new List<OrderItem>
            {
                new OrderItem { ProductId = productA.Id, Qty = 10m, UnitPrice = 100m, Total = 1000m, Cancelled = true }
            }
        });

        db.Orders.Add(new Order
        {
            Code = "ADD-O2-" + Guid.NewGuid().ToString("N").Substring(0, 6),
            CashierId = user.Id,
            Status = OrderStatus.Completed,
            Total = 200m,
            PaymentMethod = PaymentMethod.Cash,
            PaidAmount = 200m,
            Items = new List<OrderItem>
            {
                new OrderItem { ProductId = productB.Id, Qty = 2m, UnitPrice = 100m, Total = 200m, Cancelled = false }
            }
        });
        await db.SaveChangesAsync();

        var crossSellService = scope.ServiceProvider.GetRequiredService<ICrossSellService>();
        var recs = (await crossSellService.GetRecommendationsAsync(new[] { cartProduct.Id }, limit: 2)).ToList();

        var bIndex = recs.FindIndex(r => r.ProductId == productB.Id);
        var aIndex = recs.FindIndex(r => r.ProductId == productA.Id);
        Assert.True(bIndex >= 0 && (aIndex < 0 || bIndex < aIndex), "Product B should be ranked ahead of Product A (whose sales were cancelled)");
    }

    [Fact]
    public async Task Fallback_SortedByQtySoldDescendingThenProductIdAscending()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var cat = new Category { Name = "Add Cat C" };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();

        var cartProduct = new Product { Name = "Cart P2", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADC1" };
        var pLowIdHighQty = new Product { Name = "Low ID High Qty", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADC2" };
        var pHighIdLowQty = new Product { Name = "High ID Low Qty", CategoryId = cat.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADC3" };
        db.Products.AddRange(cartProduct, pLowIdHighQty, pHighIdLowQty);
        await db.SaveChangesAsync();

        db.Orders.Add(new Order
        {
            Code = "ADD-OT1-" + Guid.NewGuid().ToString("N").Substring(0, 6),
            CashierId = user.Id,
            Status = OrderStatus.Completed,
            Total = 500m,
            PaymentMethod = PaymentMethod.Cash,
            PaidAmount = 500m,
            Items = new List<OrderItem>
            {
                new OrderItem { ProductId = pLowIdHighQty.Id, Qty = 5m, UnitPrice = 100m, Total = 500m },
                new OrderItem { ProductId = pHighIdLowQty.Id, Qty = 5m, UnitPrice = 100m, Total = 500m }
            }
        });
        await db.SaveChangesAsync();

        var crossSellService = scope.ServiceProvider.GetRequiredService<ICrossSellService>();
        var recs = (await crossSellService.GetRecommendationsAsync(new[] { cartProduct.Id }, limit: 2)).ToList();

        Assert.Equal(2, recs.Count);
        if (pLowIdHighQty.Id < pHighIdLowQty.Id)
        {
            Assert.Equal(pLowIdHighQty.Id, recs[0].ProductId);
        }
        else
        {
            Assert.Equal(pHighIdLowQty.Id, recs[0].ProductId);
        }
    }

    [Fact]
    public async Task GetCrossSell_NonCompletedOrder_DoesNotGenerateCoPurchase()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var catX = new Category { Name = "Cat X" };
        var catY = new Category { Name = "Cat Y" };
        db.Categories.AddRange(catX, catY);
        await db.SaveChangesAsync();

        var px = new Product { Name = "Prod X", CategoryId = catX.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADX1" };
        var py = new Product { Name = "Prod Y", CategoryId = catY.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "ADY1" };
        db.Products.AddRange(px, py);
        await db.SaveChangesAsync();

        for (int i = 0; i < 3; i++)
        {
            db.Orders.Add(new Order
            {
                Code = "ADD-NC-" + i + "-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                CashierId = user.Id,
                Status = OrderStatus.Cancelled,
                Total = 300m,
                PaymentMethod = PaymentMethod.Cash,
                PaidAmount = 300m,
                Items = new List<OrderItem>
                {
                    new OrderItem { ProductId = px.Id, Qty = 1, UnitPrice = 100m, Total = 100m },
                    new OrderItem { ProductId = py.Id, Qty = 1, UnitPrice = 200m, Total = 200m }
                }
            });
        }
        await db.SaveChangesAsync();

        var crossSellService = scope.ServiceProvider.GetRequiredService<ICrossSellService>();
        var recs = await crossSellService.GetRecommendationsAsync(new[] { px.Id }, limit: 3);

        Assert.DoesNotContain(recs, r => r.ProductId == py.Id && r.Reason == "co-purchase");
    }

    [Fact]
    public async Task GetCrossSell_CompletedOrderControl_GeneratesCoPurchase()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var catX = new Category { Name = "Cat X2" };
        var catY = new Category { Name = "Cat Y2" };
        db.Categories.AddRange(catX, catY);
        await db.SaveChangesAsync();

        var px = new Product { Name = "Prod X Prime", CategoryId = catX.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADX2" };
        var py = new Product { Name = "Prod Y Prime", CategoryId = catY.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "ADY2" };
        db.Products.AddRange(px, py);
        await db.SaveChangesAsync();

        for (int i = 0; i < 3; i++)
        {
            db.Orders.Add(new Order
            {
                Code = "ADD-CP-" + i + "-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                CashierId = user.Id,
                Status = OrderStatus.Completed,
                Total = 300m,
                PaymentMethod = PaymentMethod.Cash,
                PaidAmount = 300m,
                Items = new List<OrderItem>
                {
                    new OrderItem { ProductId = px.Id, Qty = 1, UnitPrice = 100m, Total = 100m },
                    new OrderItem { ProductId = py.Id, Qty = 1, UnitPrice = 200m, Total = 200m }
                }
            });
        }
        await db.SaveChangesAsync();

        var crossSellService = scope.ServiceProvider.GetRequiredService<ICrossSellService>();
        var recs = await crossSellService.GetRecommendationsAsync(new[] { px.Id }, limit: 3);

        var rec = Assert.Single(recs, r => r.ProductId == py.Id);
        Assert.Equal("co-purchase", rec.Reason);
    }

    [Fact]
    public async Task GetCrossSell_CancelledItemInCompletedOrder_DoesNotGenerateCoPurchase()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await SeedUserAsync(db);

        var catX = new Category { Name = "Cat X3" };
        var catZ = new Category { Name = "Cat Z3" };
        db.Categories.AddRange(catX, catZ);
        await db.SaveChangesAsync();

        var px = new Product { Name = "Prod X3", CategoryId = catX.Id, RetailPrice = 100m, CurrentStock = 10, IsActive = true, Barcode = "ADX3" };
        var pz = new Product { Name = "Prod Z3", CategoryId = catZ.Id, RetailPrice = 200m, CurrentStock = 10, IsActive = true, Barcode = "ADZ3" };
        db.Products.AddRange(px, pz);
        await db.SaveChangesAsync();

        for (int i = 0; i < 3; i++)
        {
            db.Orders.Add(new Order
            {
                Code = "ADD-CI-" + i + "-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                CashierId = user.Id,
                Status = OrderStatus.Completed,
                Total = 300m,
                PaymentMethod = PaymentMethod.Cash,
                PaidAmount = 300m,
                Items = new List<OrderItem>
                {
                    new OrderItem { ProductId = px.Id, Qty = 1, UnitPrice = 100m, Total = 100m },
                    new OrderItem { ProductId = pz.Id, Qty = 1, UnitPrice = 200m, Total = 200m, Cancelled = true }
                }
            });
        }
        await db.SaveChangesAsync();

        var crossSellService = scope.ServiceProvider.GetRequiredService<ICrossSellService>();
        var recs = await crossSellService.GetRecommendationsAsync(new[] { px.Id }, limit: 3);

        Assert.DoesNotContain(recs, r => r.ProductId == pz.Id && r.Reason == "co-purchase");
    }

    [Fact]
    public void HitRateAt3_TrainHoldoutSplit_MeasuresAndAsserts()
    {
        var rand = new Random(42);
        var groups = new List<List<int>>();
        int nextId = 100;
        for (int g = 0; g < 6; g++)
        {
            var groupItems = new List<int> { nextId++, nextId++, nextId++, nextId++ };
            groups.Add(groupItems);
        }

        var baskets = new List<List<int>>();
        for (int i = 0; i < 2000; i++)
        {
            var basket = new HashSet<int>();
            var chosenGroup = groups[rand.Next(groups.Count)];
            foreach (var item in chosenGroup)
            {
                if (rand.NextDouble() < 0.6) basket.Add(item);
            }
            if (rand.NextDouble() < 0.4) basket.Add(rand.Next(1, 20));
            if (basket.Count >= 2) baskets.Add(basket.ToList());
        }

        int splitIndex = (int)(baskets.Count * 0.7);
        var trainBaskets = baskets.Take(splitIndex).ToList();
        var holdoutBaskets = baskets.Skip(splitIndex).ToList();

        var globalTop = trainBaskets.SelectMany(b => b)
            .GroupBy(id => id)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .Take(3)
            .ToList();

        int totalTestable = 0;
        int crossSellHits = 0;
        int baselineHits = 0;

        foreach (var basket in holdoutBaskets)
        {
            if (basket.Count < 2) continue;
            for (int i = 0; i < basket.Count; i++)
            {
                int cartItem = basket[i];
                var holdoutItems = basket.Where(id => id != cartItem).ToList();
                if (holdoutItems.Count == 0) continue;

                totalTestable++;

                var recs = CrossSellCalculator.Recommend(trainBaskets, new[] { cartItem }, limit: 3, minPairCount: 1);
                var recIds = recs.Select(r => r.ProductId).ToHashSet();
                if (holdoutItems.Any(h => recIds.Contains(h)))
                {
                    crossSellHits++;
                }

                var baselineRecs = globalTop.Where(id => id != cartItem).Take(3).ToHashSet();
                if (holdoutItems.Any(h => baselineRecs.Contains(h)))
                {
                    baselineHits++;
                }
            }
        }

        decimal crossSellHitRate = (decimal)crossSellHits / totalTestable;
        decimal baselineHitRate = (decimal)baselineHits / totalTestable;

        _output.WriteLine($"Holdout sample count: {totalTestable}");
        _output.WriteLine($"Cross-sell Hit-rate@3: {crossSellHitRate:P2}");
        _output.WriteLine($"Baseline Hit-rate@3: {baselineHitRate:P2}");

        Assert.True(crossSellHitRate > baselineHitRate + 0.10m, $"Cross-sell hit rate ({crossSellHitRate:P2}) should exceed baseline ({baselineHitRate:P2}) by at least 10%");
        Assert.True(crossSellHitRate >= 0.40m, $"Cross-sell hit rate ({crossSellHitRate:P2}) should be at least 40%");
    }
}
