using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LineLoom.Domain;

/// <summary>
/// One buyer forecast ("Supplier forecast ETD"): pieces per model / quality / colour for 12 ETD months, taken on a snapshot date.
/// Every dated sheet of the planners' "Forecast vs Actual" workbook becomes one upload; new buyer forecasts are added the same way.
/// </summary>
public class ForecastUpload : Entity
{
    public OrderBookRegion Region { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    /// <summary>Date the buyer sent the forecast (from the sheet name or typed by the planner).</summary>
    public DateOnly SnapshotDate { get; set; }
    /// <summary>First of the ETD months covered.</summary>
    public DateOnly FirstMonth { get; set; }
    /// <summary>How many months the forecast covers (chosen by the planner: first month to last month, up to 24).</summary>
    public int MonthCount { get; set; } = 12;
    [NotMapped] public DateOnly LastMonth => FirstMonth.AddMonths(Math.Max(1, MonthCount) - 1);
    public const int MaxMonths = 24;
    [MaxLength(200)] public string? SourceFile { get; set; }
    [MaxLength(120)] public string? SourceSheet { get; set; }
    public int LineCount { get; set; }
    public long TotalPcs { get; set; }
    public List<ForecastLine> Lines { get; set; } = new();
}

public class ForecastLine : Entity
{
    public Guid UploadId { get; set; }
    public ForecastUpload? Upload { get; set; }
    [MaxLength(60)] public string Model { get; set; } = "";
    [MaxLength(60)] public string? Quality { get; set; }
    [MaxLength(60)] public string? Colour { get; set; }
    /// <summary>SMV and category as written in the buyer's workbook — used only when the system (Master / order book) does not know the model.</summary>
    public decimal? FileSmv { get; set; }
    public int? FileCategory { get; set; }
    public int M1 { get; set; } public int M2 { get; set; } public int M3 { get; set; } public int M4 { get; set; }
    public int M5 { get; set; } public int M6 { get; set; } public int M7 { get; set; } public int M8 { get; set; }
    public int M9 { get; set; } public int M10 { get; set; } public int M11 { get; set; } public int M12 { get; set; }
    public int M13 { get; set; } public int M14 { get; set; } public int M15 { get; set; } public int M16 { get; set; }
    public int M17 { get; set; } public int M18 { get; set; } public int M19 { get; set; } public int M20 { get; set; }
    public int M21 { get; set; } public int M22 { get; set; } public int M23 { get; set; } public int M24 { get; set; }

    [NotMapped] public int[] Months => new[] { M1, M2, M3, M4, M5, M6, M7, M8, M9, M10, M11, M12, M13, M14, M15, M16, M17, M18, M19, M20, M21, M22, M23, M24 };
    [NotMapped] public int Pcs => Months.Sum();
    public void SetMonths(int[] v)
    {
        int G(int i) => i < v.Length ? v[i] : 0;
        M1 = G(0); M2 = G(1); M3 = G(2); M4 = G(3); M5 = G(4); M6 = G(5); M7 = G(6); M8 = G(7); M9 = G(8); M10 = G(9); M11 = G(10); M12 = G(11);
        M13 = G(12); M14 = G(13); M15 = G(14); M16 = G(15); M17 = G(16); M18 = G(17); M19 = G(18); M20 = G(19); M21 = G(20); M22 = G(21); M23 = G(22); M24 = G(23);
    }
}

/// <summary>Monthly budget in sewing minutes (the "Budget 2026" column of the Year plan sheet).</summary>
public class ForecastBudget : Entity
{
    public OrderBookRegion Region { get; set; }
    public DateOnly Month { get; set; }
    public decimal Minutes { get; set; }
}

/// <summary>Per category: which sewing lines make it and how many minutes one line gives per month (the typed columns of the FORECAST sheet).</summary>
public class ForecastCategoryPlan : Entity
{
    public OrderBookRegion Region { get; set; }
    public int CategoryNumber { get; set; }
    /// <summary>Minutes one line produces per month.</summary>
    public decimal? OutputPerLine { get; set; }
    [MaxLength(120)] public string? Lines { get; set; }
    [MaxLength(120)] public string? BackupLine { get; set; }
    [MaxLength(60)] public string? BasedModel { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
}

/// <summary>Per book: months of capacity in a year used for "Demand / month" (the sheet divides by 11.5).</summary>
public class ForecastSetting : Entity
{
    public OrderBookRegion Region { get; set; }
    public decimal WorkMonths { get; set; } = 11.5m;
}
