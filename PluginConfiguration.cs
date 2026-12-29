using Dalamud.Configuration;

namespace TomestoneProfit;

[Serializable]
public class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // Which tomestone keys to scan by default.
    public List<string> Tomestones { get; set; } = new() { "poetics", "mathematics" };

    public double Tax { get; set; } = 0.05;
    public int Horizon { get; set; } = 7;
    public double MinVelocity { get; set; } = 0.3;
    public double Rate { get; set; } // 0 = market-implied median
    public int Budget { get; set; }
    public int Top { get; set; } = 20;

    // Required by newer Dalamud IPluginConfiguration; saving is handled by the caller.
    public void Save()
    {
    }
}