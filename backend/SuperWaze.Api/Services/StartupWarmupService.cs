using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;

namespace SuperWaze.Api.Services;

/// <summary>
/// Warms EF Core query-plan compilation + JIT at startup so the FIRST real
/// /predict and /products/search request does not pay the one-time cold-start
/// cost (measured ~12s cold vs ~1s warm — the source of the "האתר תקוע" reports).
///
/// Fully defensive: it runs fire-and-forget on a background task, never blocks
/// app startup/readiness, and swallows all errors. Every query is read-only and
/// uses non-matching dummy parameters, so it changes no data — worst case it
/// simply does nothing and the first user pays the old cold cost.
/// </summary>
public sealed class StartupWarmupService : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private const string DemoHebrew = "דמו"; // "דמו"
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<StartupWarmupService>();

    public StartupWarmupService(IServiceScopeFactory scopeFactory) => _scopeFactory = scopeFactory;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Intentionally NOT awaited — warmup must never delay startup/readiness.
        _ = Task.Run(WarmAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task WarmAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var dummyIds = new[] { -1, -2 };
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            // ── /predict query shapes ───────────────────────────────────────
            await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == -1);
            await db.ShoppingLists.AsNoTracking().FirstOrDefaultAsync(l => l.ListId == -1);
            await db.ShoppingListItems.AsNoTracking().Where(i => i.ListId == -1).ToListAsync();
            await db.Stores.AsNoTracking()
                .Where(s => s.IsActive && !s.BranchName.Contains(DemoHebrew) && !s.BranchName.Contains("Pilot"))
                .Join(db.StoreChains.AsNoTracking(), s => s.ChainId, c => c.ChainId,
                      (s, c) => new { s.StoreId, c.ChainName })
                .Take(1).ToListAsync();
            await db.Products.AsNoTracking().Where(p => dummyIds.Contains(p.ProductId)).ToListAsync();
            await db.StorePricesLatest.AsNoTracking()
                .Where(p => dummyIds.Contains(p.StoreId) && dummyIds.Contains(p.ProductId)).ToListAsync();
            await db.Promotions.AsNoTracking()
                .Where(p => dummyIds.Contains(p.StoreId) && p.IsActive && p.ProductId != null
                         && dummyIds.Contains(p.ProductId!.Value)
                         && (p.StartDate == null || p.StartDate <= today)
                         && (p.EndDate == null || p.EndDate >= today)).ToListAsync();
            await db.QueueReports.AsNoTracking().Where(q => dummyIds.Contains(q.StoreId)).Take(1).ToListAsync();
            await db.CheckoutLanes.AsNoTracking()
                .Where(l => dummyIds.Contains(l.StoreId) && l.IsActive && l.LaneType != null).ToListAsync();
            await db.VehicleTypes.AsNoTracking().FirstOrDefaultAsync(v => v.VehicleTypeId == -1);

            // ── /products/search query shapes ───────────────────────────────
            await db.Products.AsNoTracking()
                .Where(p => EF.Functions.ILike(p.ProductName, "%zzzzzz%"))
                .OrderBy(p => p.ProductName.Length).Take(1).ToListAsync();
            await db.StorePricesLatest.AsNoTracking()
                .Where(sp => dummyIds.Contains(sp.ProductId))
                .GroupBy(sp => sp.ProductId)
                .Select(g => new { ProductId = g.Key, Min = g.Min(x => x.Price), Count = g.Count() })
                .ToListAsync();

            Log.Information("Startup warmup completed — predict/search query plans compiled.");
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Startup warmup skipped (non-fatal).");
        }
    }
}
