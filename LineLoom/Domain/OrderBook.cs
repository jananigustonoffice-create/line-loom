using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace LineLoom.Domain;

/// <summary>Which order book a row belongs to: SL (Blaklader, Sri Lanka) or International (Amava / Guston Amava).</summary>
public enum OrderBookRegion { SL, International }

/// <summary>
/// One line of the "All Orders" book that used to live in Excel (one row per MIE PO).
/// Only the facts are stored; every Excel formula column (lead times, adjusted date, minutes,
/// balances, FOB/CM values, ranges, status) is calculated from them.
/// </summary>
public class OrderBookEntry : Entity
{
    public OrderBookRegion Region { get; set; }
    /// <summary>Book within the region: Main, Repair Kits, Rainwear, Winter, BD…</summary>
    [MaxLength(60)] public string Segment { get; set; } = "Main";

    public DateOnly? ReceivedDate { get; set; }
    public DateOnly? RequiredDate { get; set; }
    public int StandardLeadDays { get; set; } = 120;
    /// <summary>Production must finish this many days before the required date ("After adjust 28 days").</summary>
    public int AdjustDays { get; set; } = 28;

    /// <summary>Contract no (SL) / Week (International), e.g. B-2602-w37.</summary>
    [MaxLength(60)] public string? ContractNo { get; set; }
    [MaxLength(40)] public string MiePo { get; set; } = "";
    [MaxLength(40)] public string? D365Po { get; set; }
    [MaxLength(60)] public string Model { get; set; } = "";
    [MaxLength(60)] public string? Quality { get; set; }
    [MaxLength(60)] public string? Colour { get; set; }
    public int Qty { get; set; }
    /// <summary>Sewing line, e.g. "CON 3", "Amava L15".</summary>
    [MaxLength(60)] public string? Location { get; set; }
    /// <summary>Factory part of the location ("CON", "Guston Amava"), kept for filtering.</summary>
    [MaxLength(60)] public string? Factory { get; set; }
    public decimal Smv { get; set; }
    [MaxLength(80)] public string? MainCategory { get; set; }
    [MaxLength(80)] public string? Category { get; set; }
    /// <summary>"Catogery Number" column of the SL sheet (typed in by planning).</summary>
    public int? CategoryNumber { get; set; }
    [MaxLength(500)] public string? Comments { get; set; }

    /// <summary>Pieces produced before month-by-month tracking (from an imported "Production complete" that the month columns do not explain).</summary>
    public int OpeningProduced { get; set; }
    /// <summary>OpeningProduced + sum of <see cref="Months"/>; kept in step on every save.</summary>
    public int ProducedQty { get; set; }
    public int ShippedQty { get; set; }
    public DateOnly? ShipDate { get; set; }

    public decimal? Fob { get; set; }
    public decimal? Cm { get; set; }
    [MaxLength(60)] public string? Mqc { get; set; }

    public bool Cancelled { get; set; }
    public DateOnly? CancelledOn { get; set; }
    /// <summary>Pieces taken off this line by a partial cancel. <see cref="Qty"/> is always the live quantity (original − cancelled),
    /// so every balance, minute and value column follows it automatically.</summary>
    public int CancelledQty { get; set; }
    [NotMapped] public int OriginalQty => Qty + CancelledQty;
    [MaxLength(100)] public string? SourceSheet { get; set; }

    public List<OrderBookMonth> Months { get; set; } = new();

    public void RecalcProduced() => ProducedQty = OpeningProduced + Months.Sum(m => m.Qty);

    // ---------- calculated (the old Excel formula columns) ----------
    [NotMapped] public DateOnly? StandardReqDate => ReceivedDate?.AddDays(StandardLeadDays);
    [NotMapped] public int? ActualLeadDays => ReceivedDate is { } r && RequiredDate is { } q ? q.DayNumber - r.DayNumber : null;
    [NotMapped] public int? LeadDiff => ActualLeadDays - StandardLeadDays;
    /// <summary>Production due date = required date − adjust days.</summary>
    [NotMapped] public DateOnly? ProductionDue => RequiredDate?.AddDays(-AdjustDays);
    [NotMapped] public decimal TotalMin => Qty * Smv;
    [NotMapped] public int ToBeSewn => Math.Max(0, Qty - ProducedQty);
    [NotMapped] public int BalanceToShip => Math.Max(0, Qty - ShippedQty);
    [NotMapped] public decimal ProducedMin => ProducedQty * Smv;
    [NotMapped] public decimal ToBeSewnMin => ToBeSewn * Smv;
    [NotMapped] public decimal ShippedMin => ShippedQty * Smv;
    [NotMapped] public decimal BalanceMin => BalanceToShip * Smv;
    [NotMapped] public decimal? FobValue => Fob * Qty;
    [NotMapped] public decimal? CmValue => Cm * Qty;
    [NotMapped] public decimal? FobShipped => Fob * ShippedQty;
    [NotMapped] public decimal? CmShipped => Cm * ShippedQty;
    [NotMapped] public decimal? FobBalance => Fob * BalanceToShip;
    [NotMapped] public decimal? CmBalance => Cm * BalanceToShip;
    [NotMapped] public string SmvRange => OrderBookRules.SmvRange(Smv);
    [NotMapped] public string OrderRange => OrderBookRules.OrderRange(Region, Qty);

    /// <summary>Not cancelled, not fully sewn, and the production due date has passed.</summary>
    public bool IsBacklog(DateOnly today) => !Cancelled && ToBeSewn > 0 && ProductionDue is { } d && d < today;

    /// <summary>The sheet's "Status" column: Backlog when the adjusted (production) date is before this month, else Future.</summary>
    public string SheetStatus(DateOnly today) => Cancelled ? "Cancelled"
        : ProductionDue is not { } d ? ""
        : d < new DateOnly(today.Year, today.Month, 1) ? "Backlog" : "Future";

    public string Status => Cancelled ? "Cancelled"
        : Qty > 0 && ShippedQty >= Qty ? "Shipped"
        : ShippedQty > 0 ? "Part shipped"
        : Qty > 0 && ProducedQty >= Qty ? "Produced"
        : ProducedQty > 0 ? "In production"
        : "Not started";
}

/// <summary>Pieces produced for one order book line in one calendar month (Month = 1st of the month).</summary>
public class OrderBookMonth : Entity
{
    public Guid EntryId { get; set; }
    public OrderBookEntry? Entry { get; set; }
    public DateOnly Month { get; set; }
    public int Qty { get; set; }
}

public static class OrderBookRules
{
    public static readonly string[] Segments = { "Main", "Repair Kits", "Rainwear", "Winter", "BD" };

    public static int DefaultLeadDays(OrderBookRegion r) => r == OrderBookRegion.International ? 150 : 120;

    public static string SmvRange(decimal smv) => smv switch
    {
        < 20 => "<20", < 40 => "20<=40", < 60 => "40<=60", < 80 => "60<=80", <= 100 => "80<=100", _ => ">100",
    };

    /// <summary>Same bands as the sheets: SL =IF(N&lt;100,"&lt;100",IF(N&lt;300,"100-300",">300")), International &lt;500 / 500-1000 / 1000-3000 / >3000.</summary>
    public static string OrderRange(OrderBookRegion r, int qty) => r == OrderBookRegion.SL
        ? qty switch { < 100 => "<100", < 300 => "100-300", _ => ">300" }
        : qty switch { < 500 => "<500", <= 1000 => "500-1000", <= 3000 => "1000-3000", _ => ">3000" };

    /// <summary>"CON 3" → "CON", "Guston Amava L 18-A" → "Guston Amava", "Amava S/R" → "Amava".</summary>
    public static string? FactoryOf(string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return null;
        var s = System.Text.RegularExpressions.Regex.Replace(location.Trim(), @"[\s\-]+(L\s*\d.*|S/R.*|\d.*)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        return s.Length == 0 ? location.Trim() : s;
    }

    public static string Slug(OrderBookRegion r) => r == OrderBookRegion.SL ? "SL" : "International";
    public static string Title(OrderBookRegion r) => r == OrderBookRegion.SL ? "SL Order Book" : "MM Order Book";
}

/// <summary>What a master row describes.</summary>
public enum ObMasterKind { Model, Category, MainCategory, Factory, Location, Segment, Cust, Prio, Ct, Specification, Color, FabricQul, Fab, SewingTrims, Zip, Thread, PackingTrims, PlanColumn }

/// <summary>
/// One master for both order books (SL and International): models with their SMV / quality / category, categories with their
/// main category and "Catogery Number", main categories, factories, sewing locations (with their factory) and segments.
/// Order lines keep their own copy of the values (as in Excel); the master feeds the pick lists and fills a new line in.
/// </summary>
public class OrderBookMaster : Entity
{
    public ObMasterKind Kind { get; set; }
    [MaxLength(80)] public string Name { get; set; } = "";
    /// <summary>Model: quality.</summary>
    [MaxLength(60)] public string? Quality { get; set; }
    /// <summary>Model: SMV in the SL book.</summary>
    public decimal? Smv { get; set; }
    /// <summary>Model: SMV in the International book (the factories' SMVs differ).</summary>
    public decimal? SmvIntl { get; set; }
    /// <summary>Model and Category: main category.</summary>
    [MaxLength(80)] public string? MainCategory { get; set; }
    /// <summary>Model: category.</summary>
    [MaxLength(80)] public string? Category { get; set; }
    /// <summary>Category (and Model): "Catogery Number".</summary>
    public int? CategoryNumber { get; set; }
    /// <summary>Main category: standard lead time in days for new lines.</summary>
    public int? LeadDays { get; set; }
    /// <summary>Location: the factory it belongs to (a Factory master name).</summary>
    [MaxLength(60)] public string? Factory { get; set; }
    /// <summary>Factory: place / full name, e.g. CON = AVISSAWELLA.</summary>
    [MaxLength(120)] public string? Place { get; set; }
    [MaxLength(200)] public string? Notes { get; set; }
    /// <summary>Plan Column: the formula that fills it (see <see cref="PlanFormula"/>); empty for a typed column.</summary>
    [MaxLength(300)] public string? Formula { get; set; }
    public bool Active { get; set; } = true;
}
