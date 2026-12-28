using LineLoom.Controllers;
using LineLoom.Domain;
using Xunit;

namespace LineLoom.Tests;

public class CutPrepExcelTests
{
    [Fact]
    public void Detail_sheet_lists_each_po_with_its_sizes_and_the_combined_total()
    {
        var line = new PlanLine { Region = OrderBookRegion.SL, Name = "L1" };
        CutItem Item(string po, int qty)
        {
            var row = new PlanRow { MiePo = po, Model = "M1", FabricQul = "F1", Color = "100", Qty = qty };
            return new CutItem(line, row, new PlanDates(1, default, new DateOnly(2027, 1, 5), default, default, default, false, null), default, default, default, default, false);
        }
        var sizes = new Dictionary<string, Dictionary<string, int>> { ["P1"] = new() { ["XL"] = 4, ["S"] = 6 } };

        using var book = CutPlanController.DetailWorkbook(new List<CutItem> { Item("P1", 10), Item("P2", 5) }, sizes);
        var ws = book.Worksheet("Detail");

        Assert.Equal(new[] { "Color", "MIE PO", "Line", "Cut", "ACT ETD", "Material status", "S", "XL", "Size total", "Qnty" },
            Enumerable.Range(1, 10).Select(c => ws.Cell(3, c).GetString()));
        Assert.Equal("100", ws.Cell(4, 1).GetString());
        Assert.Equal(6, ws.Cell(4, 7).GetValue<int>());
        Assert.Equal("no sizes", ws.Cell(5, 9).GetString());
        Assert.Equal("Combined total", ws.Cell(6, 1).GetString());
        Assert.Equal(10, ws.Cell(6, 9).GetValue<int>());
        Assert.Equal(15, ws.Cell(6, 10).GetValue<int>());
    }
}
