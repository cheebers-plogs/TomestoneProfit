using System.Net.Http;
using System.Text.Json;

namespace TomestoneProfit.Services;

/// <summary>Fetches market-board data from universalis.app, batched 40 ids per request.</summary>
public sealed class UniversalisService
{
    private const string Api = "https://universalis.app/api";

    private readonly HttpClient _http;

    public UniversalisService(HttpClient http)
    {
        _http = http;
    }

    public sealed class Listing
    {
        public bool Hq;
        public long PricePerUnit;
        public int Quantity;
    }

    public sealed class Sale
    {
        public bool Hq;
        public long PricePerUnit;
        public int Quantity;
        public long Timestamp; // unix seconds
    }

    public sealed class ItemData
    {
        public int ItemId;
        public bool HasData = true;
        public List<Listing> Listings = new();
        public List<Sale> History = new();
    }

    /// <summary>Price every id on the given world; items without data are dropped.</summary>
    public async Task<Dictionary<int, ItemData>> FetchAsync(string world, IEnumerable<int> ids,
        Action<string>? progress = null, CancellationToken ct = default)
    {
        var out_ = new Dictionary<int, ItemData>();
        var batches = ids.Chunk(40).ToList();
        for (var i = 0; i < batches.Count; i++)
        {
            progress?.Invoke($"Universalis: batch {i + 1}/{batches.Count}");
            var url = $"{Api}/{Uri.EscapeDataString(world)}/{string.Join(',', batches[i])}?listings=300&entries=40";
            string body;
            try
            {
                body = await _http.GetStringAsync(url, ct);
            }
            catch
            {
                continue; // skip failed batch, like the python version
            }

            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("items", out var items))
                {
                    foreach (var el in items.EnumerateArray())
                        AddItem(el, out_);
                }
                else if (root.TryGetProperty("itemID", out _))
                {
                    AddItem(root, out_);
                }
            }
            catch
            {
                // malformed batch; skip
            }

            await Task.Delay(100, ct); // be polite to the 25 req/s limit
        }
        return out_;
    }

    private static void AddItem(JsonElement el, Dictionary<int, ItemData> out_)
    {
        if (!el.TryGetProperty("itemID", out var idEl)) return;
        var data = new ItemData { ItemId = idEl.GetInt32() };
        if (el.TryGetProperty("hasData", out var hd) && hd.ValueKind == JsonValueKind.False)
            data.HasData = false;

        if (el.TryGetProperty("listings", out var listings) && listings.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in listings.EnumerateArray())
            {
                data.Listings.Add(new Listing
                {
                    Hq = l.TryGetProperty("hq", out var h) && h.ValueKind == JsonValueKind.True,
                    PricePerUnit = l.TryGetProperty("pricePerUnit", out var p) ? p.GetInt64() : 0,
                    Quantity = l.TryGetProperty("quantity", out var q) ? q.GetInt32() : 0,
                });
            }
        }

        if (el.TryGetProperty("recentHistory", out var hist) && hist.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in hist.EnumerateArray())
            {
                data.History.Add(new Sale
                {
                    Hq = h.TryGetProperty("hq", out var hh) && hh.ValueKind == JsonValueKind.True,
                    PricePerUnit = h.TryGetProperty("pricePerUnit", out var p) ? p.GetInt64() : 0,
                    Quantity = h.TryGetProperty("quantity", out var q) ? q.GetInt32() : 1,
                    Timestamp = h.TryGetProperty("timestamp", out var t) ? t.GetInt64() : 0,
                });
            }
        }

        if (data.HasData)
            out_[data.ItemId] = data;
    }
}