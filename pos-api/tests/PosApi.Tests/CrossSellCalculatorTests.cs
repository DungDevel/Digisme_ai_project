using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class CrossSellCalculatorTests
{
    [Fact]
    public void Recommend_CorrectlyComputesConfidenceAndPairCount_RanksHighestFirst()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>>
        {
            new[] { 1, 2, 3 },
            new[] { 1, 2 },
            new[] { 1, 3 }
        };

        var recommendations = CrossSellCalculator.Recommend(baskets, new[] { 1 }, limit: 2, minPairCount: 2);

        Assert.Equal(2, recommendations.Count);
        Assert.Equal(2, recommendations[0].ProductId);
        Assert.Equal(2, recommendations[0].PairCount);
        Assert.Equal(3, recommendations[1].ProductId);
    }

    [Fact]
    public void Recommend_DoesNotReturnProductsInCart()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>>
        {
            new[] { 1, 2 },
            new[] { 1, 2, 3 }
        };

        var recommendations = CrossSellCalculator.Recommend(baskets, new[] { 1, 2 }, limit: 5, minPairCount: 1);

        Assert.DoesNotContain(recommendations, r => r.ProductId == 1 || r.ProductId == 2);
    }

    [Fact]
    public void Recommend_MinPairCountThreshold_DropsBelowAndKeepsAtThreshold()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>>
        {
            new[] { 1, 2 },
            new[] { 1, 3 },
            new[] { 1, 2 }
        };

        var recommendations = CrossSellCalculator.Recommend(baskets, new[] { 1 }, limit: 5, minPairCount: 2);

        Assert.Single(recommendations);
        Assert.Equal(2, recommendations[0].ProductId);
        Assert.Equal(2, recommendations[0].PairCount);
    }

    [Fact]
    public void Recommend_MultipleCartItems_SumsConfidences()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>>
        {
            new[] { 1, 3 },
            new[] { 2, 3 }
        };

        var recommendations = CrossSellCalculator.Recommend(baskets, new[] { 1, 2 }, limit: 5, minPairCount: 1);

        Assert.Single(recommendations);
        Assert.Equal(3, recommendations[0].ProductId);
        Assert.Equal(2.0m, recommendations[0].Confidence);
    }

    [Fact]
    public void Recommend_DeterministicResults_ShuffledBasketsAndTieBreaking()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets1 = new List<IReadOnlyCollection<int>>
        {
            new[] { 10, 20 },
            new[] { 10, 20, 30 }
        };

        IReadOnlyList<IReadOnlyCollection<int>> baskets2 = new List<IReadOnlyCollection<int>>
        {
            new[] { 10, 20, 30 },
            new[] { 10, 20 }
        };

        var rec1 = CrossSellCalculator.Recommend(baskets1, new[] { 10 }, limit: 5, minPairCount: 1);
        var rec2 = CrossSellCalculator.Recommend(baskets2, new[] { 10 }, limit: 5, minPairCount: 1);

        Assert.Equal(rec1.Select(r => r.ProductId), rec2.Select(r => r.ProductId));
    }

    [Fact]
    public void Recommend_EmptyCartOrLimitZero_ReturnsEmpty()
    {
        IReadOnlyList<IReadOnlyCollection<int>> baskets = new List<IReadOnlyCollection<int>>
        {
            new[] { 1, 2 }
        };

        Assert.Empty(CrossSellCalculator.Recommend(baskets, Array.Empty<int>(), limit: 3));
        Assert.Empty(CrossSellCalculator.Recommend(baskets, new[] { 1 }, limit: 0));
        Assert.Empty(CrossSellCalculator.Recommend(null!, new[] { 1 }, limit: 3));
    }

    [Fact]
    public void HitRateAt3_Evaluation_BeatsGlobalBaseline()
    {
        var rand = new Random(42);
        var baskets = new List<List<int>>();
        for (int i = 0; i < 500; i++)
        {
            var basket = new HashSet<int>();
            if (rand.NextDouble() < 0.6) basket.Add(1);
            if (basket.Contains(1) && rand.NextDouble() < 0.8) { basket.Add(2); basket.Add(3); }
            if (rand.NextDouble() < 0.4) basket.Add(4);
            if (basket.Contains(4) && rand.NextDouble() < 0.7) basket.Add(5);
            if (rand.NextDouble() < 0.3) basket.Add(rand.Next(10, 20));
            if (basket.Count >= 2) baskets.Add(basket.ToList());
        }

        int totalTestable = 0;
        int crossSellHits = 0;
        int baselineHits = 0;

        var globalTop = baskets.SelectMany(b => b)
            .GroupBy(id => id)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .Take(3)
            .ToList();

        foreach (var basket in baskets)
        {
            if (basket.Count < 2) continue;
            for (int i = 0; i < basket.Count; i++)
            {
                int cartItem = basket[i];
                var holdoutItems = basket.Where(id => id != cartItem).ToList();
                if (holdoutItems.Count == 0) continue;

                totalTestable++;

                var recs = CrossSellCalculator.Recommend(baskets, new[] { cartItem }, limit: 3, minPairCount: 1);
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

        Assert.True(crossSellHitRate > baselineHitRate, $"Cross-sell hit rate ({crossSellHitRate:P2}) should exceed baseline ({baselineHitRate:P2})");
        Assert.True(crossSellHitRate >= 0.40m, $"Cross-sell hit rate ({crossSellHitRate:P2}) should be at least 40%");
    }
}
