namespace PosApi.Services;

public static class CrossSellCalculator
{
    public const int DefaultMinPairCount = 2;

    public static IReadOnlyList<(int ProductId, decimal Confidence, int PairCount)> Recommend(
        IReadOnlyList<IReadOnlyCollection<int>> baskets,
        IReadOnlyCollection<int> cart,
        int limit,
        int minPairCount = DefaultMinPairCount)
    {
        if (cart == null || cart.Count == 0 || limit <= 0 || baskets == null || baskets.Count == 0)
        {
            return Array.Empty<(int, decimal, int)>();
        }

        var cartSet = new HashSet<int>(cart);
        var distinctBaskets = baskets
            .Select(b => (IReadOnlyCollection<int>)new HashSet<int>(b))
            .ToList();

        var productBasketCounts = new Dictionary<int, int>();
        foreach (var basket in distinctBaskets)
        {
            foreach (var p in basket)
            {
                productBasketCounts[p] = productBasketCounts.GetValueOrDefault(p) + 1;
            }
        }

        var candidateScores = new Dictionary<int, (decimal, int)>();

        foreach (var a in cartSet)
        {
            int countA = productBasketCounts.GetValueOrDefault(a);
            if (countA == 0) continue;

            var pairCountsForA = new Dictionary<int, int>();
            foreach (var basket in distinctBaskets)
            {
                if (basket.Contains(a))
                {
                    foreach (var b in basket)
                    {
                        if (b != a && !cartSet.Contains(b))
                        {
                            pairCountsForA[b] = pairCountsForA.GetValueOrDefault(b) + 1;
                        }
                    }
                }
            }

            foreach (var kvp in pairCountsForA)
            {
                int b = kvp.Key;
                int pairCount = kvp.Value;

                if (pairCount < minPairCount) continue;

                decimal confidence = (decimal)pairCount / countA;

                var existing = candidateScores.GetValueOrDefault(b, (0m, 0));
                candidateScores[b] = (existing.Item1 + confidence, Math.Max(existing.Item2, pairCount));
            }
        }

        var sortedCandidates = candidateScores
            .Select(kvp => new
            {
                ProductId = kvp.Key,
                Score = kvp.Value.Item1,
                PairCount = kvp.Value.Item2
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.PairCount)
            .ThenBy(x => x.ProductId)
            .Take(limit)
            .Select(x => (x.ProductId, x.Score, x.PairCount))
            .ToList();

        return sortedCandidates;
    }
}
