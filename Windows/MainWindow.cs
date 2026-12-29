using System.Numerics;
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using TomestoneProfit.Services;

namespace TomestoneProfit.Windows;

public sealed class MainWindow : Window
{
    private readonly ScanService _scan;
    private readonly PluginConfiguration _config;
    private readonly Action _saveConfig;
    private readonly IPlayerState _playerState;

    private bool _busy;
    private string _status = "Idle";
    private List<ScoredItem> _rows = new();
    private List<PlanRow> _plan = new();
    private double _rate;
    private bool _rateAuto;

    public MainWindow(ScanService scan, PluginConfiguration config, Action saveConfig, IPlayerState playerState)
        : base("Tomestone Profit###TomestoneProfitWindow")
    {
        Size = new Vector2(1180, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        _scan = scan;
        _config = config;
        _saveConfig = saveConfig;
        _playerState = playerState;
    }

    /// <summary>Home world of the logged-in character (what Universalis can price on).</summary>
    private string CurrentWorld
    {
        get
        {
            try
            {
                if (_playerState.HomeWorld.IsValid)
                    return _playerState.HomeWorld.Value.Name.ToString().ToLowerInvariant();
            }
            catch { /* sheet not resolved yet */ }
            return "cerberus";
        }
    }

    public override void Draw()
    {
        DrawSettings();
        ImGui.Separator();

        if (_busy)
        {
            ImGui.TextColored(new Vector4(0.4f, 0.8f, 1f, 1f), _status);
        }
        else if (_rows.Count == 0)
        {
            if (_status != "Idle")
                ImGui.TextColored(new Vector4(1f, 0.8f, 0.4f, 1f), _status);
            else
                ImGui.TextDisabled("No scan yet. Pick your tomestones and press Scan.");
        }
        else
        {
            DrawReport();
        }
    }

    // ------------------------------------------------------------- settings

    private void DrawSettings()
    {
        foreach (var key in SpecialShopCatalogService.TomestoneItemIds.Keys)
        {
            var selected = _config.Tomestones.Contains(key, StringComparer.OrdinalIgnoreCase);
            if (ImGui.Checkbox(key, ref selected))
            {
                if (selected) _config.Tomestones.Add(key);
                else _config.Tomestones.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                _saveConfig();
            }
            if (key != "astronomy") ImGui.SameLine();
        }

        ImGui.Dummy(new Vector2(0, 6));

        ImGui.Text($"World: {CurrentWorld}");
        ImGui.SameLine();

        ImGui.SetNextItemWidth(120);
        var taxPct = (float)(_config.Tax * 100);
        if (ImGui.InputFloat("Tax %", ref taxPct)) { _config.Tax = Math.Clamp(taxPct / 100f, 0, 0.5); _saveConfig(); }
        ImGui.SameLine();

        ImGui.SetNextItemWidth(120);
        var horizon = _config.Horizon;
        if (ImGui.InputInt("Horizon (d)", ref horizon)) { _config.Horizon = Math.Max(1, horizon); _saveConfig(); }
        ImGui.SameLine();

        ImGui.SetNextItemWidth(140);
        var minVel = (float)_config.MinVelocity;
        if (ImGui.InputFloat("Min vel (u/d)", ref minVel)) { _config.MinVelocity = Math.Max(0, minVel); _saveConfig(); }
        ImGui.SameLine();

        ImGui.SetNextItemWidth(150);
        var rate = (float)_config.Rate;
        if (ImGui.InputFloat("Gil/tome (0=auto)", ref rate)) { _config.Rate = Math.Max(0, rate); _saveConfig(); }
        ImGui.SameLine();

        ImGui.SetNextItemWidth(120);
        var budget = _config.Budget;
        if (ImGui.InputInt("Budget", ref budget)) { _config.Budget = Math.Max(0, budget); _saveConfig(); }
        ImGui.SameLine();

        ImGui.SetNextItemWidth(80);
        var top = _config.Top;
        if (ImGui.InputInt("Top N", ref top)) { _config.Top = Math.Clamp(top, 1, 200); _saveConfig(); }

        ImGui.Dummy(new Vector2(0, 6));
        if (ImGui.Button("Scan")) _ = RunScanAsync();
        if (_busy)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("working...");
        }
    }

    private ScanOptions BuildOptions() => new()
    {
        World = CurrentWorld,
        Tax = _config.Tax,
        Horizon = _config.Horizon,
        MinVelocity = _config.MinVelocity,
        Rate = _config.Rate,
        Budget = _config.Budget,
        Top = _config.Top,
    };

    private async Task RunScanAsync()
    {
        if (_busy) return;
        _busy = true;
        _plan = new();
        try
        {
            var opts = BuildOptions();
            if (!_scan.IsReady)
            {
                _status = "Game data not loaded yet - try again in a few seconds.";
                return;
            }

            var keys = _config.Tomestones.Count > 0
                ? _config.Tomestones.ToList()
                : new List<string> { "poetics", "mathematics" };

            var catalog = _scan.BuildCatalog(keys, s => _status = s);
            if (catalog.Values.All(v => v.Count == 0))
            {
                _status = "Catalog empty - no tomestone shops found in game data.";
                return;
            }

            var rows = await _scan.ScanAsync(catalog, opts, s => _status = s);
            if (rows.Count == 0)
            {
                _rows = new();
                _status = "No market data for any catalog item on this world.";
                return;
            }

            if (opts.Rate > 0)
            {
                _rate = opts.Rate;
                _rateAuto = false;
            }
            else
            {
                _rate = ScanService.ImpliedRate(rows);
                _rateAuto = true;
            }

            ScanService.Annotate(rows, _rate);
            ScanService.ApplyScores(rows, _rate);
            _rows = rows
                .OrderByDescending(r => r.Score)
                .ThenByDescending(r => r.GilPerTome)
                .ToList();
            _plan = opts.Budget > 0 ? ScanService.BuildPlan(_rows, _rate, opts.Budget) : new();
            _status = $"Done: {_rows.Count} items priced on {opts.World}.";
        }
        catch (Exception ex)
        {
            _status = "Error: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    // -------------------------------------------------------------- report

    private void DrawReport()
    {
        var opts = BuildOptions();
        ImGui.Text($"World: {opts.World}  |  Tax: {_config.Tax:P0}  |  " +
                   $"Tomestone value: {_rate:N0} gil/tome ({(_rateAuto ? "market-implied median" : "user-set")})");
        ImGui.Separator();

        if (_plan.Count > 0)
        {
            var totalProfit = _plan.Sum(p => p.Profit);
            var spent = _plan.Sum(p => p.BuyUnits * p.Item.Cost);
            ImGui.TextColored(new Vector4(0.5f, 1f, 0.5f, 1f),
                $"Spend plan for {_config.Budget:N0} tomestones (spends {spent:N0}, expected profit {totalProfit:N0} gil)");
            DrawPlanTable(_plan.OrderByDescending(p => p.Profit).ToList());
            ImGui.Separator();
        }
        else if (opts.Budget > 0)
        {
            ImGui.TextDisabled("No item beats the median conversion with real demand.");
            ImGui.Separator();
        }

        DrawRankTable(_rows.Take(opts.Top).ToList());
    }

    private static void DrawRankTable(List<ScoredItem> rows)
    {
        if (ImGui.BeginTable("##rank", 12,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable
                | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Item");
            ImGui.TableSetupColumn("Tome");
            ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthFixed, 55);
            ImGui.TableSetupColumn("Ask", ImGuiTableColumnFlags.WidthFixed, 80);
            ImGui.TableSetupColumn("Net", ImGuiTableColumnFlags.WidthFixed, 80);
            ImGui.TableSetupColumn("Gil/Tome", ImGuiTableColumnFlags.WidthFixed, 80);
            ImGui.TableSetupColumn("Score g/day", ImGuiTableColumnFlags.WidthFixed, 85);
            ImGui.TableSetupColumn("Sales/d", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("7d", ImGuiTableColumnFlags.WidthFixed, 50);
            ImGui.TableSetupColumn("Depth", ImGuiTableColumnFlags.WidthFixed, 55);
            ImGui.TableSetupColumn("Sellable", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("Notes");
            ImGui.TableHeadersRow();

            foreach (var r in rows)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TextUnformatted(r.Name);
                ImGui.TableSetColumnIndex(1);
                ImGui.TextUnformatted(r.Tomestone);
                ImGui.TableSetColumnIndex(2);
                ImGui.TextUnformatted(r.Cost.ToString("N0"));
                ImGui.TableSetColumnIndex(3);
                ImGui.TextUnformatted(r.LowestAsk.ToString("N0"));
                ImGui.TableSetColumnIndex(4);
                ImGui.TextUnformatted(r.Net.ToString("N0"));
                ImGui.TableSetColumnIndex(5);
                ImGui.TextColored(
                    r.GilPerTome >= 1000 ? new Vector4(0.5f, 1f, 0.5f, 1f) : new Vector4(1, 1, 1, 1),
                    r.GilPerTome.ToString("N0"));
                ImGui.TableSetColumnIndex(6);
                ImGui.TextColored(
                    r.Score >= 1000 ? new Vector4(0.5f, 1f, 0.5f, 1f)
                    : r.Score > 0 ? new Vector4(1, 1, 1, 1)
                    : new Vector4(0.6f, 0.6f, 0.6f, 1f),
                    r.Score.ToString("N0"));
                ImGui.TableSetColumnIndex(7);
                ImGui.TextUnformatted(r.SalesPerDay.ToString("N1"));
                ImGui.TableSetColumnIndex(8);
                ImGui.TextUnformatted(r.Sold7d.ToString("N0"));
                ImGui.TableSetColumnIndex(9);
                ImGui.TextUnformatted(r.Depth.ToString("N0"));
                ImGui.TableSetColumnIndex(10);
                ImGui.TextUnformatted(r.Sellable.ToString("N0"));
                ImGui.TableSetColumnIndex(11);
                ImGui.TextColored(new Vector4(1f, 0.8f, 0.4f, 1f), r.Notes);
            }
            ImGui.EndTable();
        }
    }

    private static void DrawPlanTable(List<PlanRow> plan)
    {
        if (ImGui.BeginTable("##plan", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Item");
            ImGui.TableSetupColumn("Tome");
            ImGui.TableSetupColumn("Buy", ImGuiTableColumnFlags.WidthFixed, 70);
            ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthFixed, 80);
            ImGui.TableSetupColumn("Profit", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableHeadersRow();

            foreach (var p in plan)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TextUnformatted(p.Item.Name);
                ImGui.TableSetColumnIndex(1);
                ImGui.TextUnformatted(p.Item.Tomestone);
                ImGui.TableSetColumnIndex(2);
                ImGui.TextUnformatted(p.BuyUnits.ToString("N0"));
                ImGui.TableSetColumnIndex(3);
                ImGui.TextUnformatted((p.BuyUnits * p.Item.Cost).ToString("N0"));
                ImGui.TableSetColumnIndex(4);
                ImGui.TextColored(new Vector4(0.5f, 1f, 0.5f, 1f), p.Profit.ToString("N0"));
            }
            ImGui.EndTable();
        }
    }
}