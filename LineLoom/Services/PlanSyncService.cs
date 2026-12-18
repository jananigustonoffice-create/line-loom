using System.Globalization;
using System.Text.RegularExpressions;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public class PlanSyncReport
{
    public DateTime At { get; set; } = DateTime.Now;
    public bool Applied { get; set; }
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Deleted { get; set; }
    public List<string> Notes { get; } = new();
    public string Summary => $"{(Applied ? "Saved" : "Preview only, nothing saved")}: {Added} added, {Updated} changed, {Deleted} deleted";
}

/// <summary>Keeps the last result for the sync page.</summary>
public class PlanSyncState
{
    public PlanSyncReport? Last { get; set; }
    public DateTime? Next { get; set; }
    public readonly SemaphoreSlim Gate = new(1, 1);
}

/// <summary>
/// Mirrors the production plan workbooks the planners keep in Excel (one file per factory, one sheet per line) into the line plan:
/// a new order on the sheet is added, a changed one updated, a removed one deleted. The sheet is the master: its typed facts,
/// its own dates and its cut / input / output counts are copied. An empty count cell leaves the app's figure; the cutting
/// tracker's other entries and the row colours are never touched.
/// The factory is the name in the file name; the date in the name is ignored and the newest file of the factory is used.
/// </summary>
public class PlanSyncEngine
{
    private readonly LineLoomDbContext _db;
    private readonly IConfiguration _cfg;
    private static readonly Dictionary<string, (DateTime Stamp, long Size)> Seen = new();

    public PlanSyncEngine(LineLoomDbContext db, IConfiguration cfg) { _db = db; _cfg = cfg; }

    public static string FactoryOf(string fileName)
    {
        var n = Path.GetFileNameWithoutExtension(fileName);
        n = Regex.Replace(n, @"[-\s_]*\d{4}[-._]\d{1,2}[-._]\d{1,2}\s*$", "");
        n = Regex.Replace(n, @"^\s*PROD(UCTION)?\.?\s*PLAN\s*-?\s*", "", RegexOptions.IgnoreCase);
        return n.Trim(' ', '-', '_');
    }

    private static string Key(string? s) => Regex.Replace(s ?? "", @"[\s\-_.]", "").ToLowerInvariant();

    public async Task<PlanSyncReport> RunAsync(bool apply, bool force, CancellationToken ct = default)
    {
        var report = new PlanSyncReport { Applied = apply };
        var folder = _cfg["PlanSync:Path"];
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) { report.Notes.Add($"The plan folder is not reachable: {folder}"); return report; }

        var lines = await _db.PlanLines.IgnoreQueryFilters().Where(l => l.Region == OrderBookRegion.SL).Include(l => l.Rows).AsSplitQuery().ToListAsync(ct);
        var files = new DirectoryInfo(folder).GetFiles("*.xlsx").Where(f => !f.Name.StartsWith("~$")).ToList();
        foreach (var group in files.GroupBy(f => Key(FactoryOf(f.Name))).Where(g => g.Key.Length > 0))
        {
            var file = group.OrderByDescending(f => f.LastWriteTimeUtc).First();
            var factoryLines = lines.Where(l => Key(l.Factory) == group.Key).ToList();
            if (factoryLines.Count == 0) continue;   // not a factory of the app (other workbooks live in the same folder)
            var factory = factoryLines[0].Factory;
            var stamp = (file.LastWriteTimeUtc, file.Length);
            var seenKey = file.FullName + "|" + apply;
            if (!force && Seen.TryGetValue(seenKey, out var was) && was == stamp) continue;
            try
            {
                var temp = Path.Combine(Path.GetTempPath(), $"plansync-{Guid.NewGuid():N}.xlsx");
                try
                {
                    using (var src = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var dst = File.Create(temp)) await src.CopyToAsync(dst, ct);
                    var names = factoryLines.ToDictionary(l => Key(l.Name), l => l);
                    var grids = XlsxGrid.Read(temp, n => names.ContainsKey(Key(n)));
                    report.Notes.Add($"{factory}: file {file.Name}");
                    foreach (var g in grids) Sync(names[Key(g.Name)], g, apply, report);
                    foreach (var l in factoryLines.Where(l => !grids.Any(g => Key(g.Name) == Key(l.Name)))) report.Notes.Add($"{factory} {l.Name}: no sheet of this name in the file, left as it is.");
                }
                finally { try { File.Delete(temp); } catch { } }
                if (apply) await _db.SaveChangesAsync(ct);
                Seen[seenKey] = stamp;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _db.ChangeTracker.Clear();
                report.Notes.Add($"{factory}: could not be read ({ex.Message}). It is tried again at the next check.");
            }
        }
        return report;
    }

    // header text (spaces, dashes and dots removed, lower case) → what it fills; the first column of that name wins
    private static readonly (string Field, string[] Names)[] Headers =
    {
        ("Ct", new[] { "ct" }), ("Cust", new[] { "cust" }), ("Prio", new[] { "prio" }), ("Specification", new[] { "specification" }),
        ("MiePo", new[] { "miepo" }), ("D365Po", new[] { "d365po" }), ("Model", new[] { "model" }), ("Description", new[] { "description" }),
        ("FabricQul", new[] { "fabricqul" }), ("Color", new[] { "color" }), ("Smv", new[] { "swmn", "smn", "smv" }), ("Etd", new[] { "etd" }),
        ("Confirmed", new[] { "comfirmed", "confirmed" }), ("Qty", new[] { "qnty+%", "qnty%", "qnty", "qty" }),
        ("PlannedEff", new[] { "plannedeff%", "plannedeffi%" }), ("Eff", new[] { "eff%" }),
        ("Fab", new[] { "fab" }), ("SewingTrims", new[] { "sewingtrim" }), ("Zip", new[] { "zip" }), ("Thread", new[] { "thread" }), ("PackingTrims", new[] { "packingtrim" }), ("Note", new[] { "note" }),
    };

    private sealed record XRow(int Number, string Po, Dictionary<string, object?> V);

    private void Sync(PlanLine line, XlsxGrid g, bool apply, PlanSyncReport report)
    {
        var tag = $"{line.Factory} {line.Name}";
        var hr = Enumerable.Range(1, Math.Min(20, g.LastRow)).FirstOrDefault(r => Enumerable.Range(1, g.LastColumn).Any(c => Key(Text(g[r, c])) == "miepo"));
        if (hr == 0) { report.Notes.Add($"{tag}: no MIE PO heading found, skipped."); return; }
        var col = new Dictionary<string, int>();
        for (var c = 1; c <= g.LastColumn; c++)
        {
            var h = Key(Text(g[hr, c]));
            foreach (var (field, names) in Headers) if (!col.ContainsKey(field) && names.Contains(h)) col[field] = c;
        }
        if (!col.ContainsKey("MiePo")) { report.Notes.Add($"{tag}: MIE PO column not found, skipped."); return; }
        Columns(g, hr, col);
        if (!col.ContainsKey("Qty")) { report.Notes.Add($"{tag}: quantity column not found, skipped."); return; }

        var xl = new List<XRow>();
        for (var r = hr + 1; r <= g.LastRow; r++)
        {
            var po = Text(g[r, col["MiePo"]]);
            if (po == null) continue;
            var v = new Dictionary<string, object?>();
            foreach (var (f, c) in col) v[f] = g[r, c];
            xl.Add(new XRow(r, po, v));
        }
        var db = line.Rows.OrderBy(r => r.Seq).ToList();

        // the first order mirrored: remembered once, from the first order of the opening balance
        if (line.SyncAnchorPo == null)
        {
            if (db.Count == 0) { report.Notes.Add($"{tag}: no orders in the app yet, so no start row. Skipped."); return; }
            var first = db[0].MiePo ?? "";
            var cand = Enumerable.Range(0, xl.Count).Where(i => string.Equals(xl[i].Po, first, StringComparison.OrdinalIgnoreCase)).ToList();
            if (cand.Count == 0) { report.Notes.Add($"{tag}: the first order of the app ({first}) is not on the sheet, skipped."); return; }
            int Score(int i) { var n = 0; for (var k = 0; k < Math.Min(8, db.Count) && i + k < xl.Count; k++) if (string.Equals(xl[i + k].Po, db[k].MiePo, StringComparison.OrdinalIgnoreCase)) n++; return n; }
            var best = cand.OrderByDescending(Score).ThenByDescending(i => i).First();
            line.SyncAnchorPo = first; line.SyncAnchorNo = cand.IndexOf(best);
            report.Notes.Add($"{tag}: mirrored from sheet row {xl[best].Number} (PO {first}).");
        }
        var starts = Enumerable.Range(0, xl.Count).Where(i => string.Equals(xl[i].Po, line.SyncAnchorPo, StringComparison.OrdinalIgnoreCase)).ToList();
        if (line.SyncAnchorNo >= starts.Count) { report.Notes.Add($"{tag}: the start order {line.SyncAnchorPo} is no longer on the sheet, skipped to be safe."); return; }
        var block = xl.Skip(starts[line.SyncAnchorNo]).ToList();
        if (block.Count == 0) { report.Notes.Add($"{tag}: nothing to mirror, skipped."); return; }

        // same PO twice: matched in the order they appear
        static string K(string po, int n) => po.ToUpperInvariant() + "#" + n;
        var dbBy = new Dictionary<string, PlanRow>();
        var seenDb = new Dictionary<string, int>();
        foreach (var r in db) { var po = (r.MiePo ?? "").ToUpperInvariant(); seenDb[po] = seenDb.GetValueOrDefault(po); dbBy[K(po, seenDb[po]++)] = r; }
        var seenX = new Dictionary<string, int>();
        var keep = new HashSet<PlanRow>();
        int added = 0, updated = 0;
        for (var i = 0; i < block.Count; i++)
        {
            var x = block[i];
            var po = x.Po.ToUpperInvariant(); seenX[po] = seenX.GetValueOrDefault(po);
            if (!dbBy.TryGetValue(K(po, seenX[po]++), out var row))
            {
                row = new PlanRow { LineId = line.Id, TenantId = line.TenantId, Seq = i + 1 };
                Fill(row, x.V);
                if (apply) { _db.PlanRows.Add(row); line.Rows.Add(row); }
                added++; keep.Add(row); continue;
            }
            keep.Add(row);
            var changed = Fill(row, x.V);
            if (row.Seq != i + 1) { row.Seq = i + 1; changed = true; }
            if (changed) updated++;
        }
        // a row without a MIE PO cannot be matched to the sheet, so it is never deleted
        var gone = db.Where(r => !keep.Contains(r) && !string.IsNullOrWhiteSpace(r.MiePo)).ToList();
        if (db.Count >= 10 && gone.Count > db.Count / 2)
        {
            report.Notes.Add($"{tag}: {gone.Count} of {db.Count} orders would be deleted. That looks wrong, so nothing was changed for this line.");
            if (apply) foreach (var e in _db.ChangeTracker.Entries().Where(e => e.Entity is PlanRow pr && pr.LineId == line.Id).ToList()) { if (e.State == EntityState.Added) e.State = EntityState.Detached; else e.Reload(); }
            return;
        }
        if (apply) { _db.PlanRows.RemoveRange(gone); foreach (var r in gone) line.Rows.Remove(r); }
        report.Added += added; report.Updated += updated; report.Deleted += gone.Count;
        if (added + updated + gone.Count > 0) report.Notes.Add($"{tag}: {added} added, {updated} changed, {gone.Count} deleted" + (gone.Count > 0 ? $" ({string.Join(", ", gone.Take(8).Select(r => r.MiePo))}{(gone.Count > 8 ? " …" : "")})" : ""));
    }

    /// <summary>
    /// The columns that several headings share. The sheets head the buyer's date, the EXW week and the actual date all "ETD",
    /// and use "Cut / Input / Output" both for the dates and, further right, for the pieces done.
    /// </summary>
    private static void Columns(XlsxGrid g, int hr, Dictionary<string, int> col)
    {
        var heads = Enumerable.Range(1, g.LastColumn).Select(c => (C: c, H: Key(Text(g[hr, c])))).ToList();
        var after = col.GetValueOrDefault("Qty", col.GetValueOrDefault("Etd"));
        // the actual ETD is the last "ETD" left of the quantity; the EXW week is the column just before it
        var act = heads.LastOrDefault(x => x.H == "etd" && (!col.ContainsKey("Qty") || x.C < col["Qty"])).C;
        if (act > col.GetValueOrDefault("Etd"))
        {
            col["ActEtd"] = act;
            col["Exw"] = act - 1;
            if (!col.ContainsKey("Qty")) col["Qty"] = act + 1;   // a sheet that leaves the quantity heading empty
            after = col["Qty"];
        }
        int First(string head, int from) => heads.FirstOrDefault(x => x.C > from && x.H == head).C;
        void Add(string field, int c) { if (c > 0) col[field] = c; }
        Add("Marker", First("markerreadydate", after));
        Add("CutDate", First("cut", after)); Add("InputDate", First("input", after)); Add("OutputDate", First("output", after));
        Add("Days", First("days", after)); Add("Stock", First("stock", after));
        // the counts: the "cut / input / output" right of the stock date that hold pieces, not dates
        var stock = col.GetValueOrDefault("Stock");
        if (stock == 0) return;
        foreach (var (field, head) in new[] { ("CutQty", "cut"), ("InputQty", "input"), ("OutputQty", "output") })
            Add(field, heads.Where(x => x.C > stock && x.H == head).Select(x => x.C).FirstOrDefault(c =>
            {
                var numbers = Enumerable.Range(hr + 1, g.LastRow - hr).Select(r => g[r, c]).Where(v => v is double or DateTime).ToList();
                return numbers.Count > 0 && numbers.Count(v => v is double n && n < 40000) * 2 > numbers.Count;
            }));
        Add("Status", First("status", stock));
    }

    private static string? Text(object? o) => o switch
    {
        null => null,
        string s => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
        double d => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? d.ToString("0", CultureInfo.InvariantCulture) : d.ToString("0.##########", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd"),
        _ => o.ToString()
    };
    private static string? Cut(object? o, int max) { var t = Text(o); return t != null && t.Length > max ? t[..max] : t; }
    private static decimal Dec(object? o) => o switch { double d => Math.Round((decimal)d, 4), string s when decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) => v, _ => 0m };
    private static decimal? DecN(object? o) => o is null ? null : o is string s && !decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _) ? null : Dec(o);
    private static DateOnly? Day(object? o) => o switch { DateTime d => DateOnly.FromDateTime(d), double d when d > 20000 && d < 80000 => DateOnly.FromDateTime(DateTime.FromOADate(d)), _ => null };

    /// <summary>Copies the sheet's values onto the order; false when nothing differed.</summary>
    private static bool Fill(PlanRow r, Dictionary<string, object?> v)
    {
        var changed = false;
        void Set<T>(T now, Func<PlanRow, T> get, Action<PlanRow, T> set) { if (!EqualityComparer<T>.Default.Equals(get(r), now)) { set(r, now); changed = true; } }
        object? V(string f) => v.GetValueOrDefault(f);
        Set(Cut(V("Ct"), 30), x => x.Ct, (x, t) => x.Ct = t); Set(Cut(V("Cust"), 60), x => x.Cust, (x, t) => x.Cust = t);
        Set(Cut(V("Prio"), 30), x => x.Prio, (x, t) => x.Prio = t); Set(Cut(V("Specification"), 80), x => x.Specification, (x, t) => x.Specification = t);
        Set(Cut(V("MiePo"), 40), x => x.MiePo, (x, t) => x.MiePo = t); Set(Cut(V("D365Po"), 40), x => x.D365Po, (x, t) => x.D365Po = t);
        Set(Cut(V("Model"), 60) ?? "", x => x.Model, (x, t) => x.Model = t); Set(Cut(V("Description"), 100), x => x.Description, (x, t) => x.Description = t);
        Set(Cut(V("FabricQul"), 60), x => x.FabricQul, (x, t) => x.FabricQul = t); Set(Cut(V("Color"), 60), x => x.Color, (x, t) => x.Color = t);
        Set(Dec(V("Smv")), x => x.Smv, (x, t) => x.Smv = t); Set(Day(V("Etd")), x => x.Etd, (x, t) => x.Etd = t);
        Set(Cut(V("Exw"), 30), x => x.Exw, (x, t) => x.Exw = t); Set(Cut(V("Confirmed"), 30), x => x.Confirmed, (x, t) => x.Confirmed = t);
        Set(V("Qty") is double q ? (int)Math.Round(q) : 0, x => x.Qty, (x, t) => x.Qty = t);
        // the sheet's own dates, exactly as it shows them
        Set(Day(V("ActEtd")), x => x.ActEtd, (x, t) => x.ActEtd = t);
        Set(Day(V("Marker")), x => x.SheetMarker, (x, t) => x.SheetMarker = t); Set(Day(V("CutDate")), x => x.SheetCut, (x, t) => x.SheetCut = t);
        Set(Day(V("InputDate")), x => x.SheetInput, (x, t) => x.SheetInput = t); Set(Day(V("OutputDate")), x => x.SheetOutput, (x, t) => x.SheetOutput = t);
        Set(Day(V("Stock")), x => x.SheetStock, (x, t) => x.SheetStock = t);
        Set(V("Days") is double dd ? Math.Round((decimal)dd, 4) : (decimal?)null, x => x.SheetDays, (x, t) => x.SheetDays = t);
        // pieces done: only when the cell has a figure
        if (V("CutQty") is double cq) Set((int)Math.Round(cq), x => x.CutQty, (x, t) => x.CutQty = t);
        if (V("InputQty") is double iq) Set((int)Math.Round(iq), x => x.InputQty, (x, t) => x.InputQty = t);
        if (V("OutputQty") is double oq) Set((int)Math.Round(oq), x => x.OutputQty, (x, t) => x.OutputQty = t);
        if (Cut(V("Status"), 60) is { } status) Set<string?>(status, x => x.SheetStatus, (x, t) => x.SheetStatus = t);
        Set(DecN(V("PlannedEff")), x => x.PlannedEff, (x, t) => x.PlannedEff = t); Set(DecN(V("Eff")), x => x.Eff, (x, t) => x.Eff = t);
        Set(Cut(V("Fab"), 1000), x => x.Fab, (x, t) => x.Fab = t); Set(Cut(V("SewingTrims"), 1000), x => x.SewingTrims, (x, t) => x.SewingTrims = t);
        Set(Cut(V("Zip"), 1000), x => x.Zip, (x, t) => x.Zip = t); Set(Cut(V("Thread"), 1000), x => x.Thread, (x, t) => x.Thread = t);
        Set(Cut(V("PackingTrims"), 1000), x => x.PackingTrims, (x, t) => x.PackingTrims = t); Set(Cut(V("Note"), 500), x => x.Note, (x, t) => x.Note = t);
        return changed;
    }
}

/// <summary>Runs the sync on a timer (every few minutes) while the app is up.</summary>
public class PlanSyncHostedService : BackgroundService
{
    private readonly IServiceProvider _sp;
    private readonly IConfiguration _cfg;
    private readonly PlanSyncState _state;
    private readonly ILogger<PlanSyncHostedService> _log;
    public PlanSyncHostedService(IServiceProvider sp, IConfiguration cfg, PlanSyncState state, ILogger<PlanSyncHostedService> log) { _sp = sp; _cfg = cfg; _state = state; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!_cfg.GetValue("PlanSync:Enabled", false)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(60), ct); } catch (OperationCanceledException) { return; }
        var every = TimeSpan.FromMinutes(Math.Max(1, _cfg.GetValue("PlanSync:Minutes", 1)));
        using var timer = new PeriodicTimer(every);
        do
        {
            try { await RunAsync(_cfg.GetValue("PlanSync:Apply", false), false, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Plan sync failed; it will be retried."); }
            _state.Next = DateTime.Now.Add(every);
        }
        while (await WaitAsync(timer, ct));
    }

    public async Task<PlanSyncReport?> RunAsync(bool apply, bool force, CancellationToken ct)
    {
        if (!await _state.Gate.WaitAsync(0, ct)) return null;   // a run is already going
        try
        {
            using var scope = _sp.CreateScope();
            var report = await scope.ServiceProvider.GetRequiredService<PlanSyncEngine>().RunAsync(apply, force, ct);
            if (report.Notes.Count > 0 || report.Added + report.Updated + report.Deleted > 0)
            {
                _state.Last = report;
                _log.LogInformation("Plan sync: {Summary}", report.Summary);
                foreach (var n in report.Notes) _log.LogInformation("Plan sync: {Note}", n);
            }
            return report;
        }
        finally { _state.Gate.Release(); }
    }

    private static async Task<bool> WaitAsync(PeriodicTimer t, CancellationToken ct) { try { return await t.WaitForNextTickAsync(ct); } catch (OperationCanceledException) { return false; } }
}
