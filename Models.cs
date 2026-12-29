namespace TomestoneProfit;

/// <summary>One row of a tomestone vendor list, resolved to an item id.</summary>
public sealed record CatalogEntry(int ItemId, string Name, string Type, int Cost)
{
    /// <summary>Which tomestone this item is bought with (filled in during a scan).</summary>
    public string Tomestone { get; init; } = "";
}

/// <summary>Options for one scan; mirrors the python script's CLI flags.</summary>
public sealed record ScanOptions
{
    public string World { get; init; } = "Cerberus";
    public double Tax { get; init; } = 0.05;        // market board tax
    public int Horizon { get; init; } = 7;          // days of demand assumed sellable
    public double MinVelocity { get; init; } = 0.3; // min units/day to count as sellable
    public double Rate { get; init; }               // gil value of one tomestone; 0 = derive median
    public int Budget { get; init; }                // tomestones to spend; 0 = no plan
    public int Top { get; init; } = 20;             // rows to show in the table
}

/// <summary>One analyzed vendor item with Universalis data attached.</summary>
public sealed class ScoredItem
{
    public int ItemId { get; init; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Tomestone { get; set; } = "";
    public int Cost { get; init; }

    public long LowestAsk { get; init; }   // cheapest NQ listing
    public long ListAt { get; init; }     // realistic sell price (anchor * 0.97)
    public long Net { get; init; }        // ListAt after tax
    public double GilPerTome { get; init; }
    public double Score { get; set; }     // expected gil/day: sales/d × (net − cost×rate)
    public double SalesPerDay { get; init; }
    public long Sold7d { get; init; }
    public int Depth { get; init; }       // total NQ listing quantity
    public int Sellable { get; init; }    // units we expect to sell within the horizon
    public double LastSaleAge { get; init; } // days since last NQ sale
    public string Notes { get; set; } = "";
}

/// <summary>One line of the greedy spend plan.</summary>
public sealed class PlanRow
{
    public PlanRow(ScoredItem item, int buyUnits, long profit)
    {
        Item = item;
        BuyUnits = buyUnits;
        Profit = profit;
    }

    public ScoredItem Item { get; }
    public int BuyUnits { get; }
    public long Profit { get; }
}