using System.Globalization;

namespace LineLoom.Domain;

public enum ObKind { Text, Date, Int, Dec, Min, Money, Po, Comment, Status }

/// <summary>One column of the order book list / export. Header is the exact heading users know from the Excel sheet.</summary>
public sealed record ObColumn(string Header, ObKind Kind, Func<OrderBookEntry, object?> Value, bool Calc = false, bool Bold = false, bool Month = false);

/// <summary>
/// The column layout of each Excel book (SL = "2026-BL", International = "Myanmar-2026"), same names and order, so the
/// screen and the export look like the sheet users are used to. Helper/blank Excel columns (Column13…, Total6, Grand Total,
/// pivot leftovers) are left out; month columns are the months that have production in the rows shown.
/// </summary>
public static class OrderBookColumns
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    public static List<ObColumn> For(OrderBookRegion region, IReadOnlyList<DateOnly> months, bool money, bool shipDate)
    {
        static int MonthQty(OrderBookEntry e, DateOnly m) => e.Months.Where(x => x.Month == m).Sum(x => x.Qty);
        var c = new List<ObColumn>();
        void Add(string h, ObKind k, Func<OrderBookEntry, object?> v, bool calc = false, bool bold = false, bool month = false) => c.Add(new(h, k, v, calc, bold, month));

        if (region == OrderBookRegion.SL)
        {
            Add("RECEVIED DATE", ObKind.Date, e => e.ReceivedDate);
            Add("REQ DATE", ObKind.Date, e => e.RequiredDate, bold: true);
            Add("STANDARD LEAD TIME", ObKind.Int, e => e.StandardLeadDays);
            Add("REQ DATE as per standerd lead time", ObKind.Date, e => e.StandardReqDate, true);
            Add("ACTUAL LEAD TIME", ObKind.Int, e => e.ActualLeadDays, true);
            Add("After Adujest 28 days", ObKind.Date, e => e.ProductionDue, true);
            Add("DIFF", ObKind.Int, e => e.LeadDiff, true);
            Add("CONTRACT NO", ObKind.Text, e => e.ContractNo);
            Add("MIE PO", ObKind.Po, e => e.MiePo);
            Add("D365 PO", ObKind.Text, e => e.D365Po);
            Add("MODEL", ObKind.Text, e => e.Model);
            Add("QUALITY", ObKind.Text, e => e.Quality);
            Add("COLOUR", ObKind.Text, e => e.Colour);
            Add("QTY", ObKind.Int, e => e.Qty, bold: true);
            Add("Location", ObKind.Text, e => e.Location);
            Add("REQ MONTH", ObKind.Int, e => e.RequiredDate?.Month, true);
            Add("PRO: MONTH", ObKind.Int, e => e.ProductionDue?.Month, true);
            Add("SMV", ObKind.Dec, e => e.Smv);
            Add("TOTAL SMV", ObKind.Min, e => e.TotalMin, true);
            Add("Main Category", ObKind.Text, e => e.MainCategory);
            Add("CATEGORY", ObKind.Text, e => e.Category);
            Add("COMMENTS", ObKind.Comment, e => e.Comments);
            Add("Production complete", ObKind.Int, e => e.ProducedQty, true);
            foreach (var m in months) Add(m.ToString("MMM yyyy", En), ObKind.Int, e => MonthQty(e, m) is var q && q != 0 ? q : null, month: true);
            Add("To be sew", ObKind.Int, e => e.ToBeSewn, true, true);
            Add("Ship date", ObKind.Date, e => e.ShipDate);
            Add("Shipped Qty", ObKind.Int, e => e.ShippedQty);
            Add("Shipped Min", ObKind.Min, e => e.ShippedMin, true);
            Add("Balance to ship", ObKind.Int, e => e.BalanceToShip, true);
            Add("Production complete - TTL MN", ObKind.Min, e => e.ProducedMin, true);
            foreach (var m in months) Add(m.ToString("MMM yyyy", En) + "-", ObKind.Min, e => MonthQty(e, m) is var q && q != 0 ? q * e.Smv : null, true, month: true);
            Add("To be sew - TTL MN", ObKind.Min, e => e.ToBeSewnMin, true);
            if (money)
            {
                Add("FOB", ObKind.Money, e => e.Fob);
                Add("FOB Value", ObKind.Money, e => e.FobValue, true);
                Add("CM", ObKind.Money, e => e.Cm);
                Add("CM Value", ObKind.Money, e => e.CmValue, true);
                Add("FOB Value (shipped)", ObKind.Money, e => e.FobShipped, true);
                Add("CM Value (Shipped)", ObKind.Money, e => e.CmShipped, true);
                Add("FOB Value (Balanced)", ObKind.Money, e => e.FobBalance, true);
                Add("CM Value (Balanced)", ObKind.Money, e => e.CmBalance, true);
            }
            Add("Catogery Number", ObKind.Int, e => e.CategoryNumber);
            Add("Status", ObKind.Status, e => e.SheetStatus(Services.Clock.Today), true);
            Add("Order range", ObKind.Text, e => e.OrderRange, true);
            Add("smv range", ObKind.Text, e => e.SmvRange, true);
            Add("MCQ", ObKind.Text, e => e.Mqc ?? (e.Model + e.Quality + e.Colour));
            Add("Cancelled Qty", ObKind.Int, e => e.CancelledQty > 0 ? e.CancelledQty : null);
        }
        else
        {
            Add("Rec Date", ObKind.Date, e => e.ReceivedDate);
            Add("Req Date", ObKind.Date, e => e.RequiredDate, bold: true);
            Add("Standed Lead Time", ObKind.Int, e => e.StandardLeadDays);
            Add("Actual Lead time", ObKind.Int, e => e.ActualLeadDays, true);
            Add("Diff", ObKind.Int, e => e.LeadDiff, true);
            Add("Standerd Req Date", ObKind.Date, e => e.StandardReqDate, true);
            Add("After Adjust 28 days", ObKind.Date, e => e.ProductionDue, true);
            Add("MIE PO", ObKind.Po, e => e.MiePo);
            Add("D365 PO", ObKind.Text, e => e.D365Po);
            Add("Week", ObKind.Text, e => e.ContractNo);
            Add("Model", ObKind.Text, e => e.Model);
            Add("Quality", ObKind.Text, e => e.Quality);
            Add("Colour", ObKind.Text, e => e.Colour);
            Add("Qty", ObKind.Int, e => e.Qty, bold: true);
            Add("Location", ObKind.Text, e => e.Location);
            Add("Req Month", ObKind.Int, e => e.RequiredDate?.Month, true);
            Add("After Adjust 28 days Month", ObKind.Int, e => e.ProductionDue?.Month, true);
            Add("S.M.V", ObKind.Dec, e => e.Smv);
            Add("TOTAL MN", ObKind.Min, e => e.TotalMin, true);
            Add("Main Category", ObKind.Text, e => e.MainCategory);
            Add("Category", ObKind.Text, e => e.Category);
            Add("Production complete", ObKind.Int, e => e.ProducedQty, true);
            foreach (var m in months) Add(m.ToString("yyyy MMMM", En) + " Produced Pcs", ObKind.Int, e => MonthQty(e, m) is var q && q != 0 ? q : null, month: true);
            Add("To be sew", ObKind.Int, e => e.ToBeSewn, true, true);
            if (shipDate) Add("Ship date", ObKind.Date, e => e.ShipDate);
            Add("Shipped Qty", ObKind.Int, e => e.ShippedQty);
            Add("Balance to ship", ObKind.Int, e => e.BalanceToShip, true);
            Add("Production complete - TTL MN", ObKind.Min, e => e.ProducedMin, true);
            foreach (var m in months) Add(m.ToString("yyyy MMMM", En) + " Produced Mints", ObKind.Min, e => MonthQty(e, m) is var q && q != 0 ? q * e.Smv : null, true, month: true);
            Add("To be sew - TTL MN", ObKind.Min, e => e.ToBeSewnMin, true);
            Add("Shipped Qty- TTL MN", ObKind.Min, e => e.ShippedMin, true);
            Add("Balance to ship - TTL MN", ObKind.Min, e => e.BalanceMin, true);
            Add("Comments", ObKind.Comment, e => e.Comments);
            Add("MQC", ObKind.Text, e => e.Mqc);
            if (money)
            {
                Add("CM", ObKind.Money, e => e.Cm);
                Add("FOB", ObKind.Money, e => e.Fob);
                Add("CM Value", ObKind.Money, e => e.CmValue, true);
                Add("FOB Value", ObKind.Money, e => e.FobValue, true);
                Add("CM Value (Shipped)", ObKind.Money, e => e.CmShipped, true);
                Add("FOB Value (Shipped)", ObKind.Money, e => e.FobShipped, true);
                Add("CM Value (Balance)", ObKind.Money, e => e.CmBalance, true);
                Add("FOB Value (Balance)", ObKind.Money, e => e.FobBalance, true);
            }
            Add("smv range", ObKind.Text, e => e.SmvRange, true);
            Add("order range", ObKind.Text, e => e.OrderRange, true);
            Add("support date", ObKind.Text, e => e.RequiredDate?.ToString("MMM", En), true);
            Add("Cancelled Qty", ObKind.Int, e => e.CancelledQty > 0 ? e.CancelledQty : null);
        }
        return c;
    }

    /// <summary>Screen text for a value, formatted the way the sheet shows it.</summary>
    public static string Show(ObKind k, object? v) => v switch
    {
        null => "",
        DateOnly d => d.ToString("dd-MMM-yy", En),
        int n => n.ToString("N0", En),
        decimal n when k == ObKind.Min => n.ToString("N0", En),
        decimal n when k == ObKind.Money => n.ToString("N2", En),
        decimal n => n.ToString("0.##", En),
        _ => v.ToString() ?? "",
    };
}
