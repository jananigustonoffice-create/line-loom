using LineLoom.Data;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

/// <summary>
/// OU-06: stores the line loading once a day (the first check after midnight, factory-local) so past days can be reported exactly as they were.
/// Idempotent: a tenant that already has today's snapshot is skipped. Failures are logged and retried at the next check.
/// </summary>
public class SnapshotHostedService : BackgroundService
{
    private readonly IServiceProvider _sp;
    private readonly ILogger<SnapshotHostedService> _log;
    public SnapshotHostedService(IServiceProvider sp, ILogger<SnapshotHostedService> log) { _sp = sp; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(45), ct); } catch (OperationCanceledException) { return; }   // let startup (migrations / seeding) finish
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try { await RunOnceAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Nightly line-loading snapshot failed; it will be retried."); }
        }
        while (await WaitAsync(timer, ct));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer t, CancellationToken ct) { try { return await t.WaitForNextTickAsync(ct); } catch (OperationCanceledException) { return false; } }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LineLoomDbContext>();
        var reports = scope.ServiceProvider.GetRequiredService<ReportService>();
        var today = Clock.Today;
        foreach (var tenantId in await db.Tenants.Select(t => t.Id).ToListAsync(ct))
        {
            if (await db.LineLoadingSnapshots.IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenantId && s.SnapshotDate == today, ct)) continue;
            var n = await reports.TakeSnapshotAsync(tenantId);
            _log.LogInformation("Line-loading snapshot for {Date}: {Rows} rows (tenant {Tenant}).", today, n, tenantId);
        }
    }
}
