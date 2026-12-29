# Tomestone Profit (Dalamud plugin)

In-game port of the workspace's `tomestone_scan.py`: finds the best item to spend
Allagan tomestones on for market-board profit.

Open with `/tomestones` (or `/tomes` is not bound; use the full command).

## What it does

1. **Vendor list** — read straight from the game's own `SpecialShop` sheet
   (Lumina), the same data that drives the tomestone exchange NPCs. The client
   data does not record which currency a slot costs (the cost item id is a
   placeholder), so tomestone shops are identified by a hardcoded map of shop
   RowIds (language-independent, one entry per tomestone: poetics, aphorism,
   astronomy, aesthetics, heliometry, mathematics, mnemonics) with a shop-name
   keyword fallback for shops added by future patches. Every sellable slot in a
   matched shop contributes its received item, deduped by item id keeping the
   lowest cost. No wiki scraping, no name resolution — vendor tables match the
   wiki (e.g. Poetics helm 345 / chest 510).
2. **Pricing** — batches of 40 ids against `universalis.app/api/<World>/<ids>`
   (listings=300, entries=40). Items with no data are untradeable or have a dead
   market on that world and get dropped. This is the plugin's only external data
   source: market-board prices aren't in the game client.
3. **Ranking** — `gil_per_tome = min(lowest ask, median recent sale) * 0.97 * (1 - tax) / cost`.
   With gil/tome = 0 the market-implied rate is the median gil-per-tome across the
   catalog. Rows get the same warning notes as the python report ("no sale in 14d",
   "too slow-moving", "crowded listings", "poor conversion").
4. **Spend plan** — set a Budget and it greedily buys the highest gil/tome items
   first, showing units, cost and expected profit.

## Build

Requires the .NET 10 SDK and the Dalamud dev libraries.

- **Windows:** Dalamud dev folder defaults to `%AppData%\XIVLauncher\Dev\Dalamud\`
  (enable dev plugin loading in XIVLauncher settings first).
- **Linux (XIVLauncher):** dev libs live in `~/.xlcore/dalamud/Hooks/dev/` —
  the csproj already defaults to that path.

Either way: if your folder differs, set `DalamudLibPath` (trailing slash), then
`dotnet build -c Release`. Output lands in
`bin/Release/net10.0/TomestoneProfit/latest.zip`.

Load it by extracting that zip into the dev plugins folder
(`%AppData%\XIVLauncher\devPlugins\TomestoneProfit\` on Windows,
`~/.xlcore/devPlugins/TomestoneProfit/` on Linux), or use
`/xlplugins > Dev > Local Dev Plugins`.

## Notes / caveats

- Building the catalog needs the game's Excel sheets loaded (i.e. be in game);
  the Scan button tells you to wait a few seconds if they aren't ready yet.
- Only normal-quality receive entries are scanned; HQ-only slots are skipped.
- The legacy allegory/compass/law tomestones have no `SpecialShop` rows in the
  current game data, so they're no longer offered; the three newer tomestones
  (aphorism, heliometry, mnemonics) are.
- Universalis data can be ~30 min stale; confirm big purchases in game.
- The plugin ID in the csproj/repo manifest is a placeholder; claim a real one
  from the Dalamud plugin developer Discord before publishing to a repo.
- Universalis limits: 25 req/s, 8 connections — the service batches and delays
  to stay well under.