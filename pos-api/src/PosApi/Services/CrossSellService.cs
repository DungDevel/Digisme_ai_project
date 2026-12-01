using Microsoft.EntityFrameworkCore;
using PosApi.Data;
using PosApi.Domain;

namespace PosApi.Services;

public class CrossSellRecommendationDto
{
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal RetailPrice { get; set; }
    public string Reason { get; set; } = string.Empty; // "co-purchase" or "category-fallback"
    public decimal? Confidence { get; set; }
    public int? PairCount { get; set; }
}

public interface ICrossSellService
{
    Task<IReadOnlyList<CrossSellRecommendationDto>> GetRecommendationsAsync(IReadOnlyList<int> productIds, int limit);
}

public class CrossSellService : ICrossSellService
{
    private readonly AppDbContext _db;

    public CrossSellService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<CrossSellRecommendationDto>> GetRecommendationsAsync(IReadOnlyList<int> productIds, int limit)
    {
        if (productIds == null || productIds.Count == 0 || limit <= 0)
        {
            return Array.Empty<CrossSellRecommendationDto>();
        }

        var cartSet = productIds.Distinct().ToList();

        var validOrders = await _db.Orders
            .Where(o => o.Status == OrderStatus.Completed || o.Status == OrderStatus.PartiallyReturned)
            .Include(o => o.Items)
            .ToListAsync();

        var baskets = validOrders
            .Select(o => o.Items
                .Where(i => !i.Cancelled)
                .Select(i => i.ProductId)
                .Distinct()
                .ToList())
            .Where(b => b.Count > 0)
            .ToList();

        int fetchLimit = limit * 3;
        var rawRecommendations = CrossSellCalculator.Recommend(baskets, cartSet, fetchLimit);

        var recommendedProductIds = rawRecommendations.Select(r => r.ProductId).ToList();
        var allProductIdsToFetch = recommendedProductIds.Union(cartSet).Distinct().ToList();
        var productsMap = await _db.Products
            .Where(p => allProductIdsToFetch.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        var results = new List<CrossSellRecommendationDto>();
        var addedProductIds = new HashSet<int>(cartSet);

        foreach (var rec in rawRecommendations)
        {
            if (results.Count >= limit) break;
            if (productsMap.TryGetValue(rec.ProductId, out var prod))
            {
                if (prod.IsActive && prod.CurrentStock > 0 && !addedProductIds.Contains(prod.Id))
                {
                    results.Add(new CrossSellRecommendationDto
                    {
                        ProductId = prod.Id,
                        Name = prod.Name,
                        RetailPrice = prod.RetailPrice,
                        Reason = "co-purchase",
                        Confidence = rec.Confidence,
                        PairCount = rec.PairCount
                    });
                    addedProductIds.Add(prod.Id);
                }
            }
        }

        if (results.Count < limit)
        {
            var cartCategoryIds = cartSet
                .Where(id => productsMap.ContainsKey(id))
                .Select(id => productsMap[id].CategoryId)
                .Distinct()
                .ToHashSet();

            if (cartCategoryIds.Count > 0)
            {
                var qtySoldMap = validOrders
                    .SelectMany(o => o.Items)
                    .Where(i => !i.Cancelled)
                    .GroupBy(i => i.ProductId)
                    .ToDictionary(g => g.Key, g => g.Sum(i => i.Qty));

                var fallbackCandidates = await _db.Products
                    .Where(p => p.IsActive && p.CurrentStock > 0)
                    .ToListAsync();


                var sortedFallback = fallbackCandidates
                    .Where(p => cartCategoryIds.Contains(p.CategoryId) && !addedProductIds.Contains(p.Id))
                    .Select(p => new
                    {
                        Product = p,
                        TotalQty = qtySoldMap.GetValueOrDefault(p.Id, 0m)
                    })
                    .OrderByDescending(x => x.TotalQty)
                    .ThenBy(x => x.Product.Id)
                    .ToList();

                foreach (var item in sortedFallback)
                {
                    if (results.Count >= limit) break;
                    results.Add(new CrossSellRecommendationDto
                    {
                        ProductId = item.Product.Id,
                        Name = item.Product.Name,
                        RetailPrice = item.Product.RetailPrice,
                        Reason = "category-fallback",
                        Confidence = null,
                        PairCount = null
                    });
                    addedProductIds.Add(item.Product.Id);
                }
            }
        }

        return results;
    }
}
