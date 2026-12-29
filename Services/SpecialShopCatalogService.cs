using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace TomestoneProfit.Services;

/// <summary>
/// Builds tomestone vendor catalogs from the game's own SpecialShop sheet (via Lumina),
/// so no wiki scraping or name resolution is needed. The client data does not link slots
/// to a currency item id (ItemCost is a placeholder; CostType=2 marks "shop currency"),
/// so tomestone shops are identified by shop RowId (language-independent, from the
/// ShopRowIds map) with a shop-name keyword fallback. Every sellable slot in a matched
/// shop contributes its received (normal-quality) item, deduped by item id keeping the
/// lowest cost.
/// </summary>
public sealed class SpecialShopCatalogService
{
    // Tomestone config key -> item id of that tomestone's currency item in the Item sheet.
    // Verified against the live Item sheet (e.g. 28 = Allagan Tomestone of Poetics).
    public static readonly Dictionary<string, uint> TomestoneItemIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["poetics"] = 28,
        ["mathematics"] = 48,
        ["aesthetics"] = 46,
        ["astronomy"] = 43,
        ["aphorism"] = 42,
        ["heliometry"] = 47,
        ["mnemonics"] = 49,
    };

    // Tomestone config key -> SpecialShop RowIds that pay out with that tomestone
    // (shops with sellable slots; captured from an in-game `/tomestones debug` dump,
    // 7.x client). RowIds are language-independent, so this also covers non-English
    // clients where shop-name matching would fail. Name matching remains as a fallback
    // for shops added by future patches.
    public static readonly Dictionary<string, uint[]> ShopRowIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["poetics"] = [1769533, 1769534, 1769565, 1769649, 1769651, 1769729, 1769730,
                      1769732, 1769733, 1769737, 1769781, 1769850, 1769851, 1769852,
                      1769853, 1769907, 1769908, 1769910, 1770051, 1770052, 1770053,
                      1770054, 1770319, 1770320, 1770322, 1770436, 1770606, 1770607,
                      1770614, 1770691, 1770692, 1770699],
        ["aphorism"] = [1770434, 1770435],
        ["astronomy"] = [1770437, 1770438, 1770446],
        ["aesthetics"] = [1770764, 1770765, 1770766],
        ["heliometry"] = [1770767, 1770768, 1770769, 1770770],
        ["mathematics"] = [1770911, 1770912, 1770913, 1770994],
        ["mnemonics"] = [1770980, 1770981, 1770982],
    };

    private readonly IDataManager _data;

    private static bool ShopMatchesKey(string key) =>
        TomestoneItemIds.ContainsKey(key) || ShopRowIds.ContainsKey(key);

    private static bool ShopMatchesShop(Lumina.Excel.Sheets.SpecialShop shop, string key)
    {
        if (ShopRowIds.TryGetValue(key, out var ids) && ids.Contains(shop.RowId))
            return true;
        // Name fallback: shop names like "Allagan Tomestones of Poetics (DoW)" contain
        // the tomestone's distinguishing word. Works on English clients; the RowId map
        // above covers other languages once populated.
        return shop.Name.ToString().Contains(key, StringComparison.OrdinalIgnoreCase);
    }

    public SpecialShopCatalogService(IDataManager data)
    {
        _data = data;
    }

    /// <summary>True once the game's Excel sheets are loaded.</summary>
    public bool IsReady => _data.GetExcelSheet<SpecialShop>() is not null;

    /// <summary>
    /// Build vendor catalogs for the given tomestone keys straight from game data.
    /// Pure in-memory, no network. Unknown keys simply yield empty lists.
    /// </summary>
    public Dictionary<string, List<CatalogEntry>> Build(
        IEnumerable<string> keys, Action<string>? progress = null)
    {
        var catalog = new Dictionary<string, List<CatalogEntry>>();
        var shops = _data.GetExcelSheet<SpecialShop>();
        if (shops is null) return catalog; // not loaded yet; caller checks IsReady

        foreach (var key in keys)
        {
            if (!ShopMatchesKey(key))
            {
                progress?.Invoke($"Unknown tomestone '{key}', skipping.");
                continue;
            }

            var best = new Dictionary<int, CatalogEntry>();
            var slotCount = 0;
            foreach (var shop in shops)
            {
                // The client data does not record which currency a slot costs (ItemCost is
                // a placeholder, e.g. 1=gil, with CostType=2 marking "shop currency"), so
                // tomestone shops are identified by shop: known RowId, else shop name.
                if (!ShopMatchesShop(shop, key)) continue;

                foreach (var slot in shop.Item)
                {
                    // Currency-purchase entry: CostType != 0 (0 = plain gil/none) with an amount.
                    var cost = 0;
                    foreach (var c in slot.ItemCosts)
                    {
                        if (c.CostType != 0 && c.CurrencyCost > 0)
                        {
                            cost = (int)c.CurrencyCost;
                            break;
                        }
                    }
                    if (cost == 0) continue;

                    // Prefer the normal-quality receive entry; fall back to any valid one.
                    var recv = default(SpecialShop.ItemStruct.ReceiveItemsStruct);
                    foreach (var r in slot.ReceiveItems)
                    {
                        if (!r.Item.IsValid) continue;
                        if (!r.ReceiveHq) { recv = r; break; }
                        if (recv.Item.RowId == 0) recv = r;
                    }
                    if (recv.Item.RowId == 0) continue;

                    var category = slot.Category.Count > 0 && slot.Category[0].IsValid
                        ? slot.Category[0].Value.Name.ToString()
                        : "";

                    var id = (int)recv.Item.RowId;
                    if (!best.TryGetValue(id, out var cur) || cost < cur.Cost)
                        best[id] = new CatalogEntry(id, recv.Item.Value.Name.ToString(), category, cost);
                    slotCount++;
                }
            }

            if (best.Count == 0)
                progress?.Invoke($"{key}: no shops sell anything for this tomestone.");
            else
                progress?.Invoke($"{key}: {best.Count} items ({slotCount} shop slots)");

            catalog[key] = best.Values.OrderBy(e => e.Cost).ToList();
        }
        return catalog;
    }

    /// <summary>
    /// Diagnostic dump of the raw SpecialShop sheet to chat: what shops exist, what their
    /// slots' ItemCosts/ReceiveItems actually contain, and which currency item ids appear.
    /// Used to verify the matching assumptions against the live client data.
    /// </summary>
    public void DebugDump(IChatGui chat)
    {
        var shops = _data.GetExcelSheet<SpecialShop>();
        if (shops is null) { chat.Print("[TP] SpecialShop sheet not loaded."); return; }

        chat.Print($"[TP] SpecialShop rows: {shops.Count}");
        var costItemIds = new Dictionary<uint, int>();
        var costTypes = new Dictionary<byte, int>();
        var tomestoneShops = 0;
        foreach (var shop in shops)
        {
            var name = shop.Name.ToString();
            var isTome = name.Contains("tomestone", StringComparison.OrdinalIgnoreCase)
                         || name.Contains("Allagan", StringComparison.OrdinalIgnoreCase);
            if (isTome) tomestoneShops++;

            var sellable = 0;
            var sample = "";
            foreach (var slot in shop.Item)
            {
                foreach (var c in slot.ItemCosts)
                {
                    if (c.ItemCost.RowId == 0 && c.CurrencyCost == 0) continue;
                    costItemIds[c.ItemCost.RowId] = costItemIds.GetValueOrDefault(c.ItemCost.RowId) + 1;
                    costTypes[c.CostType] = costTypes.GetValueOrDefault(c.CostType) + 1;
                }

                var hasRecv = false;
                foreach (var r in slot.ReceiveItems)
                    if (r.Item.IsValid) { hasRecv = true; break; }
                var hasCost = false;
                foreach (var c in slot.ItemCosts)
                    if (c.CostType != 0 && c.CurrencyCost > 0) { hasCost = true; if (sample == "") sample = $"{c.CurrencyCost}(t{c.CostType})"; }
                if (hasRecv && hasCost) sellable++;
            }

            // One line per tomestone-named shop: RowId + UseCurrencyType let us build the
            // language-independent RowId map from this dump.
            if (isTome)
                chat.Print($"[TP] shop row={shop.RowId} curType={shop.UseCurrencyType} sellable={sellable} sample={sample} '{name}'");
        }

        chat.Print($"[TP] Shops with 'tomestone'/'Allagan' in name: {tomestoneShops}");
        chat.Print("[TP] CostType usage: " + string.Join(", ",
            costTypes.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}x{kv.Value}")));
        chat.Print("[TP] ItemCost ids seen: " + string.Join(", ",
            costItemIds.OrderByDescending(kv => kv.Value).Take(15)
                .Select(kv => $"{kv.Key}x{kv.Value}")));
        foreach (var (key, tomeId) in TomestoneItemIds)
            chat.Print($"[TP]   {key}={tomeId}: {(costItemIds.TryGetValue(tomeId, out var n) ? $"{n} slots" : "NOT FOUND")}");
    }
}