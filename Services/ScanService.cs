namespace TomestoneProfit.Services;

/// <summary>
/// Orchestrates a full scan: in-game SpecialShop catalog -> Universalis pricing ->
/// gil-per-tome ranking -> optional greedy spend plan. Port of tomestone_scan.py's
/// main(), except the vendor list comes from the game's own data instead of a wiki.
/// </summary>
public sealed class ScanService
{
    private const long Day = 86400;

    private readonly SpecialShopCatalogService _catalog;
    private readonly UniversalisService _universalis;

    public ScanService(SpecialShopCatalogService catalog, UniversalisService universalis)
    {
        _catalog = catalog;
        _universalis = universalis;
    }

    /// <summary>True once the game's Excel sheets are loaded and catalogs can be built.</summary>
    public bool IsReady => _catalog.IsReady;

    /// <summary>Build vendor catalogs for the given tomestone keys from in-game data.</summary>
    public Dictionary<string, List<CatalogEntry>> BuildCatalog(
        IEnumerable<string> keys, Action<string>? progress = null) => _catalog.Build(keys, progress);

    /// <summary>Price every catalog entry and rank by gil-per-tome.</summary>
    public async Task<List<ScoredItem>> ScanAsync(
        Dictionary<string, List<CatalogEntry>> catalog, ScanOptions opts,
        Action<string>? progress = null, CancellationToken ct = default)
    {
        var entries = catalog
            .SelectMany(kv => kv.Value.Select(e => e with { Tomestone = kv.Key }))
            .ToList();
        var ids = entries.Select(e => e.ItemId).Distinct().OrderBy(i => i).ToList();
        progress?.Invoke($"Pricing {ids.Count} unique items on {opts.World}");

        var market = await _universalis.FetchAsync(opts.World, ids, progress, ct);

        var rows = new List<ScoredItem>();
        foreach (var e in entries)
        {
            if (!market.TryGetValue(e.ItemId, out var data)) continue; // untradeable or dead market
            var row = Analyze(e, data, opts);
            if (row is not null) rows.Add(row);
        }
        return rows;
    }

    private static ScoredItem? Analyze(CatalogEntry e, UniversalisService.ItemData data, ScanOptions o)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var listings = data.Listings
            .Where(l => !l.Hq && l.Quantity > 0 && l.PricePerUnit > 0)
            .ToList();
        var sold = data.History.Where(h => !h.Hq).ToList();

        var lowest = listings.Count > 0 ? listings.Min(l => l.PricePerUnit) : 0;
        var depth = listings.Sum(l => l.Quantity);

        double velocity;
        double lastSaleAge;
        long realistic;
        if (sold.Count > 0)
        {
            var oldest = sold.Min(h => h.Timestamp);
            var newest = sold.Max(h => h.Timestamp);
            var days = Math.Max((now - oldest) / (double)Day, 1.0);
            velocity = sold.Sum(h => (double)h.Quantity) / days;
            lastSaleAge = (now - newest) / (double)Day;
            var medianSale = Median(sold.Select(h => (double)h.PricePerUnit));
            var anchor = lowest > 0 ? Math.Min(lowest, medianSale) : medianSale;
            realistic = (long)(anchor * 0.97);
        }
        else
        {
            velocity = 0;
            lastSaleAge = 999;
            realistic = lowest > 0 ? (long)(lowest * 0.97) : 0;
        }

        if (realistic <= 0) return null;

        var net = (long)(realistic * (1 - o.Tax));
        var gilPerTome = (double)net / e.Cost;
        var sellable = velocity >= o.MinVelocity
            ? (int)Math.Min(depth, Math.Max(1, velocity * o.Horizon))
            : 0;
        var sold7d = sold.Where(h => h.Timestamp >= now - 7 * Day).Sum(h => (long)h.Quantity);

        return new ScoredItem
        {
            ItemId = e.ItemId,
            Name = e.Name,
            Type = e.Type,
            Tomestone = e.Tomestone,
            Cost = e.Cost,
            LowestAsk = lowest,
            ListAt = realistic,
            Net = net,
            GilPerTome = Math.Round(gilPerTome, 1),
            SalesPerDay = Math.Round(velocity, 2),
            Sold7d = sold7d,
            Depth = depth,
            Sellable = sellable,
            LastSaleAge = Math.Round(lastSaleAge, 1),
        };
    }

    /// <summary>Derive the market-implied gil value of a tomestone: median gil/tome.</summary>
    public static double ImpliedRate(IEnumerable<ScoredItem> rows) =>
        Median(rows.Select(r => r.GilPerTome));

    /// <summary>Add warning notes to each row (same rules as the python report).</summary>
    public static void Annotate(List<ScoredItem> rows, double rate)
    {
        foreach (var r in rows)
        {
            var notes = new List<string>();
            if (r.LastSaleAge > 14) notes.Add("no sale in 14d");
            if (r.Sellable == 0) notes.Add("too slow-moving");
            if (r.Depth >= 30 && r.SalesPerDay < 1) notes.Add("crowded listings");
            if (r.GilPerTome < rate * 0.5) notes.Add("poor conversion");
            r.Notes = string.Join("; ", notes);
        }
    }

    /// <summary>
    /// Composite "best value likely to sell" score: expected gil profit per day =
    /// sales/day × (net sale price − what the tomestone is worth on the market).
    /// Dead stock (no sales) and items whose conversion is worse than the market
    /// median score 0 and sink to the bottom of the report.
    /// </summary>
    public static void ApplyScores(List<ScoredItem> rows, double rate)
    {
        foreach (var r in rows)
        {
            var margin = r.Net - r.Cost * rate;
            r.Score = margin > 0 ? Math.Round(r.SalesPerDay * margin) : 0;
        }
    }

    /// <summary>Greedy spend plan: buy the highest gil/tome items until the budget runs out.</summary>
    public static List<PlanRow> BuildPlan(List<ScoredItem> rows, double rate, int budget)
    {
        var plan = new List<PlanRow>();
        var spent = 0;
        foreach (var r in rows.OrderByDescending(r => r.GilPerTome))
        {
            if (r.GilPerTome <= rate || r.Sellable <= 0 || spent >= budget) continue;
            var take = Math.Min(r.Sellable, (budget - spent) / r.Cost);
            if (take <= 0) continue;
            spent += take * r.Cost;
            plan.Add(new PlanRow(r, take, (long)(take * (r.Net - r.Cost * rate))));
        }
        return plan;
    }

    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return 0;
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) / 2.0 : sorted[mid];
    }
}