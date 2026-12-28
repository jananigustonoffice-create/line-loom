using LineLoom.Domain;

namespace LineLoom.Services;

/// <summary>
/// The main category of a line plan order, for the category cards. A plan row only has a Description (mostly the take category),
/// so it is looked up: the order book line of its PO and model, then the model, then the description.
/// </summary>
public class PlanMainCategory
{
    public const string None = "NO MAIN CATEGORY";

    /// <summary>What an order book line says.</summary>
    public record Book(string? MiePo, string? Model, string? Category, string? MainCategory);

    private readonly Dictionary<string, string> _po, _bookModel, _bookCategory, _masterModel, _masterCategory, _names;

    public PlanMainCategory(IEnumerable<Book> book, IEnumerable<OrderBookMaster> master)
    {
        var lines = book.Where(b => Key(b.MainCategory) != null).ToList();
        var items = master.ToList();
        _po = Most(lines.Select(b => (PoKey(b.MiePo, b.Model), b.MainCategory)));
        _bookModel = Most(lines.Select(b => (Key(b.Model), b.MainCategory)));
        _bookCategory = Most(lines.Select(b => (Key(b.Category), b.MainCategory)));
        _masterModel = Most(items.Where(m => m.Kind == ObMasterKind.Model).Select(m => (Key(m.Name), m.MainCategory)));
        _masterCategory = Most(items.Where(m => m.Kind == ObMasterKind.Category).Select(m => (Key(m.Name), m.MainCategory)));
        _names = Most(items.Where(m => m.Kind == ObMasterKind.MainCategory).Select(m => (Key(m.Name), (string?)m.Name))
            .Concat(lines.Select(b => (Key(b.MainCategory), b.MainCategory))));
    }

    public string Of(PlanRow row)
    {
        var description = Key(row.Description);
        var found = Find(_po, PoKey(row.MiePo, row.Model)) ?? Find(_masterModel, Key(row.Model)) ?? Find(_bookModel, Key(row.Model))
            ?? Find(_names, description) ?? Find(_masterCategory, description) ?? Find(_bookCategory, description);
        return found?.ToUpperInvariant() ?? None;
    }

    private static string? Key(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();
    private static string? PoKey(string? po, string? model) => Key(po) is { } p && Key(model) is { } m ? p + "\n" + m : null;
    private static string? Find(Dictionary<string, string> map, string? key) => key != null && map.TryGetValue(key, out var v) ? v : null;

    /// <summary>Key → the value given most often.</summary>
    private static Dictionary<string, string> Most(IEnumerable<(string? Key, string? Value)> pairs) => pairs
        .Where(p => p.Key != null && !string.IsNullOrWhiteSpace(p.Value))
        .GroupBy(p => p.Key!)
        .ToDictionary(g => g.Key, g => g.GroupBy(p => p.Value!.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v.Count()).ThenBy(v => v.Key).First().Key);
}
