using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class OrderBookMasterVm
{
    public ObMasterKind Kind { get; set; }
    public string? Q { get; set; }
    public bool ShowInactive { get; set; }
    public PagedResult<OrderBookMaster> Page { get; set; } = null!;
    public Dictionary<ObMasterKind, int> Counts { get; set; } = new();
    /// <summary>SL / International orders using each name (case-insensitive).</summary>
    public Dictionary<string, int> UsageSl { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> UsageIntl { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public OrderBookMaster? Editing { get; set; }
    public List<string> MainCategories { get; set; } = new();
    public List<string> Categories { get; set; } = new();
    public List<string> Factories { get; set; } = new();
    public List<string> PlanColumnNames { get; set; } = new();
    public int MissingFromLines { get; set; }
    public bool CanEdit { get; set; }
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// One master for both order books (SL and International): Model, Category, Main Category, Factory, Location, Segment,
/// so new lines can be added with known values. A model keeps an SMV for each book, since the factories' SMVs differ.
/// </summary>
[Route("OrderBook/Master")]
public class OrderBookMasterController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public OrderBookMasterController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    public const string Path = "/OrderBook/Master";
    private bool CanEdit => Me.Has(Permissions.OrdersEdit) || Me.Has(Permissions.MastersEdit);
    private static string Url_(ObMasterKind k) => $"{Path}?kind={k}";
    private IQueryable<OrderBookMaster> Of(ObMasterKind k) => _db.OrderBookMasters.Where(m => m.Kind == k);

    public static string Label(ObMasterKind k) => k switch
    {
        ObMasterKind.Model => "Model",
        ObMasterKind.Category => "Category",
        ObMasterKind.MainCategory => "Main Category",
        ObMasterKind.Factory => "Factory",
        ObMasterKind.Segment => "Segment",
        ObMasterKind.Location => "Location",
        ObMasterKind.PlanColumn => "Plan Column",
        _ => PlanMasters.All.First(x => x.Kind == k).Label,
    };

    /// <summary>Columns typed in for each kind, in order (also the order for paste-from-Excel).</summary>
    public static string[] Fields(ObMasterKind k) => k switch
    {
        ObMasterKind.Model => new[] { "Model", "Quality", "SMV (SL)", "S.M.V (MM)", "Main Category", "Category", "Catogery Number" },
        ObMasterKind.Category => new[] { "Category", "Main Category", "Catogery Number" },
        ObMasterKind.MainCategory => new[] { "Main Category", "Standard lead time" },
        ObMasterKind.Factory => new[] { "Factory", "Place" },
        ObMasterKind.Segment => new[] { "Segment" },
        ObMasterKind.Location => new[] { "Location", "Factory" },
        ObMasterKind.PlanColumn => new[] { "Plan Column", "Position" },
        _ => new[] { Label(k) },
    };

    private async Task<Dictionary<string, int>> UsageAsync(OrderBookRegion r, ObMasterKind k)
    {
        var book = _db.OrderBook.Where(e => e.Region == r);
        if (k == ObMasterKind.PlanColumn) return new(StringComparer.OrdinalIgnoreCase);
        // the line plan lists are counted on the plan orders, not on the order book
        if (PlanMasters.All.FirstOrDefault(x => x.Kind == k) is { Value: not null } plan)
        {
            var counted = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in await _db.PlanRows.AsNoTracking().Where(x => x.Line!.Region == r).ToListAsync())
                foreach (var value in PlanMasters.Values(plan.Material, plan.Value(row))) counted[value] = counted.GetValueOrDefault(value) + 1;
            return counted;
        }
        IQueryable<string?> names = k switch
        {
            ObMasterKind.Model => book.Select(e => (string?)e.Model),
            ObMasterKind.Category => book.Select(e => e.Category),
            ObMasterKind.MainCategory => book.Select(e => e.MainCategory),
            ObMasterKind.Factory => book.Select(e => e.Factory),
            ObMasterKind.Segment => book.Select(e => (string?)e.Segment),
            _ => book.Select(e => e.Location),
        };
        var rows = await names.Where(s => s != null && s != "").GroupBy(s => s).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in rows) d[x.Key!.Trim()] = d.GetValueOrDefault(x.Key!.Trim()) + x.N;
        return d;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(ObMasterKind kind = ObMasterKind.Model, string? q = null, bool inactive = false,
        Guid? edit = null, bool add = false, int page = 1, int pageSize = 50)
    {
        var vm = await BuildAsync(kind, q, inactive, page, pageSize);
        if (CanEdit)
        {
            if (edit != null) vm.Editing = await Of(kind).FirstOrDefaultAsync(m => m.Id == edit);
            else if (add) vm.Editing = new OrderBookMaster { Id = Guid.Empty, Kind = kind };
        }
        return View("~/Views/OrderBook/Master.cshtml", vm);
    }

    private async Task<OrderBookMasterVm> BuildAsync(ObMasterKind kind, string? q, bool inactive, int page, int pageSize)
    {
        var list = Of(kind);
        if (!inactive) list = list.Where(m => m.Active);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var s = q.Trim();
            list = list.Where(m => m.Name.Contains(s) || (m.Quality != null && m.Quality.Contains(s)) || (m.MainCategory != null && m.MainCategory.Contains(s))
                || (m.Category != null && m.Category.Contains(s)) || (m.Notes != null && m.Notes.Contains(s))
                || (m.Factory != null && m.Factory.Contains(s)) || (m.Place != null && m.Place.Contains(s)));
        }
        var counts = await _db.OrderBookMasters.Where(m => m.Active).GroupBy(m => m.Kind).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        var sl = await UsageAsync(OrderBookRegion.SL, kind);
        var intl = await UsageAsync(OrderBookRegion.International, kind);
        var known = (await Of(kind).Select(m => m.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = sl.Keys.Concat(intl.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => kind == ObMasterKind.Model || PlanMasters.All.Any(x => x.Kind == kind) || !decimal.TryParse(n, NumberStyles.Any, CultureInfo.InvariantCulture, out _));
        return new OrderBookMasterVm
        {
            Kind = kind, Q = q, ShowInactive = inactive, CanEdit = CanEdit,
            Page = await list.OrderBy(m => m.Name).ToPagedAsync(page, pageSize),
            Counts = counts.ToDictionary(x => x.Key, x => x.N),
            UsageSl = sl, UsageIntl = intl,
            MissingFromLines = used.Count(n => !known.Contains(n)),
            MainCategories = await Of(ObMasterKind.MainCategory).Where(m => m.Active).OrderBy(m => m.Name).Select(m => m.Name).ToListAsync(),
            Categories = await Of(ObMasterKind.Category).Where(m => m.Active).OrderBy(m => m.Name).Select(m => m.Name).ToListAsync(),
            PlanColumnNames = await Of(ObMasterKind.PlanColumn).Where(m => m.Active).OrderBy(m => m.CreatedAt).Select(m => m.Name).ToListAsync(),
            Factories = await Of(ObMasterKind.Factory).Where(m => m.Active).OrderBy(m => m.Name).Select(m => m.Name).ToListAsync(),
        };
    }

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > max ? s.Trim()[..max] : s.Trim());
    private static object Snap(OrderBookMaster m) => new { m.Kind, m.Name, m.Quality, m.Smv, m.SmvIntl, m.MainCategory, m.Category, m.CategoryNumber, m.LeadDays, m.Factory, m.Place, m.Formula, m.Active };

    [HttpPost("Save")]
    public async Task<IActionResult> Save(ObMasterKind kind, Guid? id, string? name, string? quality, decimal? smv, decimal? smvIntl, string? mainCategory,
        string? category, int? categoryNumber, int? leadDays, string? factory, string? place, string? notes, bool active = true, string? side = null, string? formula = null)
    {
        if (!CanEdit) return Forbid();
        var errors = new List<string>();
        var n = Clean(name, 80);
        if (n == null) errors.Add($"{Label(kind)} is required.");
        if (smv < 0 || smvIntl < 0) errors.Add("SMV cannot be negative.");
        if (categoryNumber < 0 || leadDays < 0) errors.Add("Numbers cannot be negative.");
        if (n != null && await Of(kind).AnyAsync(m => m.Name == n && m.Id != (id ?? Guid.Empty)))
            errors.Add($"{Label(kind)} '{n}' is already in the master.");
        OrderBookMaster? m = null;
        if (id != null && id != Guid.Empty)
        {
            m = await Of(kind).FirstOrDefaultAsync(x => x.Id == id);
            if (m is null) return NotFound();
        }
        var typedFormula = kind == ObMasterKind.PlanColumn && !string.IsNullOrWhiteSpace(formula) ? formula.Trim() : null;
        if (kind == ObMasterKind.PlanColumn && n != null)
        {
            var changing = PlanFormula.ChangeableName(n);
            if (changing != null && typedFormula == null) errors.Add($"'{changing}' is already a column. Type a formula to change how it is calculated.");
            else if (changing == null && PlanColumns.Headings.Contains(n, StringComparer.OrdinalIgnoreCase))
                errors.Add($"'{n}' is already a column of the line plan. Only {string.Join(", ", PlanFormula.Changeable)} can be given a new formula.");
            if (typedFormula?.Length > 300) errors.Add("The formula is too long (300 letters at most).");
            else if (typedFormula != null)
            {
                var typedColumns = (await Of(kind).Where(x => x.Active && x.Formula == null && x.Id != (id ?? Guid.Empty)).Select(x => x.Name).ToListAsync())
                    .Where(x => PlanFormula.ChangeableName(x) == null);
                if (PlanFormula.Check(typedFormula, typedColumns) is { } wrong) errors.Add("Formula: " + wrong);
            }
        }
        if (errors.Count > 0)
        {
            var vm =await BuildAsync(kind, null, false, 1, 50);
            var draft = m ?? new OrderBookMaster { Id = Guid.Empty, Kind = kind };
            draft.Name = name ?? ""; draft.Quality = quality; draft.Smv = smv; draft.SmvIntl = smvIntl; draft.MainCategory = mainCategory; draft.Category = category;
            draft.CategoryNumber = categoryNumber; draft.LeadDays = leadDays; draft.Factory = factory; draft.Place = place; draft.Notes = notes; draft.Formula = formula; draft.Active = active;
            vm.Editing = draft; vm.Errors = errors;
            return View("~/Views/OrderBook/Master.cshtml", vm);
        }
        var isNew = m is null;
        var before = isNew ? null : Snap(m!);
        if (isNew) { m = new OrderBookMaster { Kind = kind }; _db.OrderBookMasters.Add(m); }
        m!.Name = n!;
        m.Quality = kind == ObMasterKind.Model ? Clean(quality, 60) : null;
        m.Smv = kind == ObMasterKind.Model ? smv : null;
        m.SmvIntl = kind == ObMasterKind.Model ? smvIntl : null;
        m.MainCategory = kind is ObMasterKind.Model or ObMasterKind.Category ? Clean(mainCategory, 80) : null;
        m.Category = kind == ObMasterKind.Model ? Clean(category, 80) : null;
        m.CategoryNumber = kind is ObMasterKind.Model or ObMasterKind.Category ? categoryNumber : null;
        m.LeadDays = kind == ObMasterKind.MainCategory ? leadDays : null;
        m.Factory = kind == ObMasterKind.Location ? Clean(factory, 60) ?? OrderBookRules.FactoryOf(n) : null;
        m.Place = kind == ObMasterKind.Factory ? Clean(place, 120)
            : kind == ObMasterKind.PlanColumn && Clean(place, 100) is { } anchor ? (side == "before" ? "before:" : "after:") + anchor : null;
        m.Notes = Clean(notes, 200);
        m.Formula = typedFormula;
        m.Active = active;
        _audit.Record("OrderBookMaster", m.Id.ToString(), $"{(isNew ? "Added" : "Updated")} order book master {Label(kind)} '{m.Name}'",
            isNew ? "Create" : "Update", before: before, after: Snap(m));
        await _db.SaveChangesAsync();
        var moved = kind == ObMasterKind.Location ? await SyncLineFactoryAsync(m.Name, m.Factory) : 0;
        TempData["toast_ok"] = $"{Label(kind)} '{m.Name}' saved." + (moved > 0 ? $" {moved} orders on this location now show factory {m.Factory}." : "");
        return LocalRedirect(Url_(kind));
    }

    /// <summary>The factory of an order line follows its location, so a location's factory change is carried to its lines (both books).</summary>
    private async Task<int> SyncLineFactoryAsync(string location, string? factory)
    {
        if (string.IsNullOrWhiteSpace(factory)) return 0;
        var n = await _db.OrderBook.Where(e => e.Location == location && (e.Factory == null || e.Factory != factory))
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.Factory, factory));
        if (n > 0)
        {
            _audit.Record("OrderBook", null, $"Factory of {n} orders on location '{location}' set to {factory} (Location master)", "Update");
            await _db.SaveChangesAsync();
        }
        return n;
    }

    [HttpPost("Delete")]
    public async Task<IActionResult> Delete(ObMasterKind kind, Guid id)
    {
        if (!CanEdit) return Forbid();
        var m = await Of(kind).FirstOrDefaultAsync(x => x.Id == id);
        if (m is null) return NotFound();
        _db.OrderBookMasters.Remove(m);
        _audit.Record("OrderBookMaster", m.Id.ToString(), $"Deleted order book master {Label(kind)} '{m.Name}'", "Delete", before: Snap(m));
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"{Label(kind)} '{m.Name}' deleted. Order lines that use it are not changed.";
        return LocalRedirect(Url_(kind));
    }

    /// <summary>Paste rows from Excel: one per line, columns in <see cref="Fields"/> order, tab or comma separated. Existing names are updated.</summary>
    [HttpPost("Bulk")]
    public async Task<IActionResult> Bulk(ObMasterKind kind, string? text)
    {
        if (!CanEdit) return Forbid();
        var byName = (await Of(kind).ToListAsync()).ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        int added = 0, updated = 0;
        var touched = new List<OrderBookMaster>();
        static decimal? Dec(string? s) => decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : null;
        static int? Int(string? s) => int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : null;
        foreach (var line in (text ?? "").Split('\n'))
        {
            var c = line.TrimEnd('\r').Split(line.Contains('\t') ? '\t' : ',').Select(x => x.Trim()).ToArray();
            string? At(int i) => i < c.Length && c[i].Length > 0 ? c[i] : null;
            var n = Clean(At(0), 80);
            if (n == null || n.Equals(Fields(kind)[0], StringComparison.OrdinalIgnoreCase)) continue;   // blank or heading row
            if (!byName.TryGetValue(n, out var m)) { m = new OrderBookMaster { Kind = kind, Name = n }; _db.OrderBookMasters.Add(m); byName[n] = m; added++; } else updated++;
            switch (kind)
            {
                case ObMasterKind.Model:
                    m.Quality = Clean(At(1), 60) ?? m.Quality; m.Smv = Dec(At(2)) ?? m.Smv; m.SmvIntl = Dec(At(3)) ?? m.SmvIntl;
                    m.MainCategory = Clean(At(4), 80) ?? m.MainCategory; m.Category = Clean(At(5), 80) ?? m.Category; m.CategoryNumber = Int(At(6)) ?? m.CategoryNumber; break;
                case ObMasterKind.Category:
                    m.MainCategory = Clean(At(1), 80) ?? m.MainCategory; m.CategoryNumber = Int(At(2)) ?? m.CategoryNumber; break;
                case ObMasterKind.MainCategory:
                    m.LeadDays = Int(At(1)) ?? m.LeadDays; break;
                case ObMasterKind.Factory:
                    m.Place = Clean(At(1), 120) ?? m.Place; break;
                case ObMasterKind.Location:
                    m.Factory = Clean(At(1), 60) ?? m.Factory ?? OrderBookRules.FactoryOf(n); break;
            }
            m.Active = true; touched.Add(m);
        }
        if (added + updated > 0)
        {
            _audit.Record("OrderBookMaster", null, $"Pasted order book master {Label(kind)}: {added} added, {updated} updated", "Import");
            await _db.SaveChangesAsync();
            if (kind == ObMasterKind.Location)
                foreach (var loc in touched.Where(x => x.Factory != null).Distinct().ToList()) await SyncLineFactoryAsync(loc.Name, loc.Factory);
        }
        TempData[added + updated > 0 ? "toast_ok" : "toast_err"] = added + updated > 0 ? $"{added} added, {updated} updated." : "Nothing to add: paste one row per line.";
        return LocalRedirect(Url_(kind));
    }

    /// <summary>Adds every Model / Category / Main Category / Factory / Location / Segment either book's lines use but the master does not have yet (values from the latest line).</summary>
    [HttpPost("Load")]
    public async Task<IActionResult> Load(ObMasterKind kind)
    {
        if (!CanEdit) return Forbid();
        var added = await FillFromLinesAsync();
        if (added > 0)
        {
            _audit.Record("OrderBookMaster", null, $"Filled order book master from SL and MM orders: {added} added", "Import");
            await _db.SaveChangesAsync();
        }
        TempData["toast_ok"] = added > 0 ? $"{added} master rows added from the orders." : "The master already has every value the orders use.";
        return LocalRedirect(Url_(kind));
    }

    private async Task<int> FillFromLinesAsync()
    {
        var lines = await _db.OrderBook
            .Select(e => new { e.Region, e.Model, e.Quality, e.Smv, e.MainCategory, e.Category, e.CategoryNumber, e.Location, e.Factory, e.Segment, e.RequiredDate, e.CreatedAt }).ToListAsync();
        var have = (await _db.OrderBookMasters.Select(m => new { m.Kind, m.Name }).ToListAsync()).Select(x => (x.Kind, x.Name.ToUpperInvariant())).ToHashSet();
        var added = 0;
        void Add(OrderBookMaster m)
        {
            m.Name = Clean(m.Name, 80) ?? "";
            // a bare number is a misplaced cell from an old sheet (e.g. 2023-BD), not a category / location name
            if (m.Kind != ObMasterKind.Model && decimal.TryParse(m.Name, NumberStyles.Any, CultureInfo.InvariantCulture, out _)) return;
            if (m.Name.Length == 0 || !have.Add((m.Kind, m.Name.ToUpperInvariant()))) return;
            _db.OrderBookMasters.Add(m); added++;
        }
        static T? Most<T>(IEnumerable<T?> xs) => xs.Where(x => x != null).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

        foreach (var g in lines.Where(l => !string.IsNullOrWhiteSpace(l.Model)).GroupBy(l => l.Model.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var newest = g.OrderByDescending(l => l.RequiredDate).ThenByDescending(l => l.CreatedAt).ToList();
            var last = newest[0];
            decimal? Smv(OrderBookRegion r) => newest.Where(l => l.Region == r).Select(l => l.Smv).FirstOrDefault(x => x > 0) is var s && s > 0 ? s : null;
            Add(new OrderBookMaster
            {
                Kind = ObMasterKind.Model, Name = g.Key, Quality = Clean(last.Quality, 60) ?? Most(g.Select(l => l.Quality)),
                Smv = Smv(OrderBookRegion.SL), SmvIntl = Smv(OrderBookRegion.International),
                MainCategory = Clean(last.MainCategory, 80) ?? Most(g.Select(l => l.MainCategory)), Category = Clean(last.Category, 80) ?? Most(g.Select(l => l.Category)),
                CategoryNumber = last.CategoryNumber ?? Most(g.Select(l => l.CategoryNumber)),
            });
        }
        foreach (var g in lines.Where(l => !string.IsNullOrWhiteSpace(l.Category)).GroupBy(l => l.Category!.Trim(), StringComparer.OrdinalIgnoreCase))
            Add(new OrderBookMaster { Kind = ObMasterKind.Category, Name = g.Key, MainCategory = Clean(Most(g.Select(l => l.MainCategory?.Trim())), 80), CategoryNumber = Most(g.Select(l => l.CategoryNumber)) });
        foreach (var g in lines.Where(l => !string.IsNullOrWhiteSpace(l.MainCategory)).GroupBy(l => l.MainCategory!.Trim(), StringComparer.OrdinalIgnoreCase))
            Add(new OrderBookMaster { Kind = ObMasterKind.MainCategory, Name = g.Key });
        foreach (var g in lines.Where(l => !string.IsNullOrWhiteSpace(l.Location)).GroupBy(l => l.Location!.Trim(), StringComparer.OrdinalIgnoreCase))
            Add(new OrderBookMaster { Kind = ObMasterKind.Location, Name = g.Key, Factory = Clean(Most(g.Select(l => l.Factory?.Trim())), 60) ?? OrderBookRules.FactoryOf(g.Key) });
        foreach (var f in lines.Select(l => l.Factory?.Trim()).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase))
            Add(new OrderBookMaster { Kind = ObMasterKind.Factory, Name = f!, Place = KnownPlaces.GetValueOrDefault(f!) });
        foreach (var sg in OrderBookRules.Segments.Concat(lines.Select(l => l.Segment?.Trim() ?? "")).Distinct(StringComparer.OrdinalIgnoreCase))
            Add(new OrderBookMaster { Kind = ObMasterKind.Segment, Name = sg });
        // the line plan lists: every value the plan orders use
        var planRows = await _db.PlanRows.AsNoTracking().ToListAsync();
        foreach (var plan in PlanMasters.All)
            foreach (var value in planRows.SelectMany(r => PlanMasters.Values(plan.Material, plan.Value(r))).Distinct(StringComparer.OrdinalIgnoreCase))
                if (have.Add((plan.Kind, value.ToUpperInvariant()))) { _db.OrderBookMasters.Add(new OrderBookMaster { Kind = plan.Kind, Name = value }); added++; }
        // locations saved before they had a factory
        foreach (var m in await _db.OrderBookMasters.Where(m => m.Kind == ObMasterKind.Location && m.Factory == null).ToListAsync())
        { m.Factory = OrderBookRules.FactoryOf(m.Name); added++; }
        return added;
    }

    /// <summary>Factory places from the SL workbook's "Line Specification" sheet.</summary>
    private static readonly Dictionary<string, string> KnownPlaces = new(StringComparer.OrdinalIgnoreCase)
    { ["CON"] = "AVISSAWELLA", ["CML"] = "THABUTHTHEGAMA", ["MGA"] = "IBULANA", ["GLL"] = "THALAWA" };

    [HttpGet("Export")]
    public async Task<IActionResult> Export(ObMasterKind kind)
    {
        var rows = await Of(kind).OrderBy(m => m.Name).ToListAsync();
        var sl = await UsageAsync(OrderBookRegion.SL, kind);
        var intl = await UsageAsync(OrderBookRegion.International, kind);
        var heads = Fields(kind).Concat(new[] { "Notes", "Active", "SL orders", "MM orders" }).ToArray();
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Label(kind));
        for (var i = 0; i < heads.Length; i++) { ws.Cell(1, i + 1).Value = heads[i]; ws.Cell(1, i + 1).Style.Font.Bold = true; ws.Cell(1, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8ECF8"); }
        var r = 2;
        foreach (var m in rows)
        {
            var vals = kind switch
            {
                ObMasterKind.Model => new object?[] { m.Name, m.Quality, m.Smv, m.SmvIntl, m.MainCategory, m.Category, m.CategoryNumber },
                ObMasterKind.Category => new object?[] { m.Name, m.MainCategory, m.CategoryNumber },
                ObMasterKind.MainCategory => new object?[] { m.Name, m.LeadDays },
                ObMasterKind.Factory => new object?[] { m.Name, m.Place },
                ObMasterKind.Segment => new object?[] { m.Name },
                _ => new object?[] { m.Name, m.Factory ?? OrderBookRules.FactoryOf(m.Name) },
            };
            var c = 1;
            foreach (var v in vals.Concat(new object?[] { m.Notes, m.Active ? "Yes" : "No", sl.GetValueOrDefault(m.Name), intl.GetValueOrDefault(m.Name) }))
                ws.Cell(r, c++).Value = v switch { null => Blank.Value, decimal d => d, int i => i, _ => v.ToString() };
            r++;
        }
        ws.Range(1, 1, Math.Max(1, r - 1), heads.Length).SetAutoFilter();
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(8, 50);
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Order book master - {Label(kind)} {Today:yyyy-MM-dd}.xlsx");
    }
}
