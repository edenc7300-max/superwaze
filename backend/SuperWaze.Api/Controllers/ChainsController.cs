using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;

namespace SuperWaze.Api.Controllers;

/// <summary>
/// Public endpoint — no auth required.
/// Returns the chain registry with live-computed stats for the Data Coverage page.
/// </summary>
[ApiController]
[Route("api/chains")]
public sealed class ChainsController : ControllerBase
{
    private readonly AppDbContext _db;
    public ChainsController(AppDbContext db) => _db = db;

    // GET /api/chains
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct = default)
    {
        // Chain metadata
        var chains = await _db.StoreChains.AsNoTracking()
            .OrderBy(c => c.ChainName)
            .ToListAsync(ct);

        // All non-demo store (storeId, chainId) pairs — pulled once, grouped in memory
        var storePairs = await _db.Stores.AsNoTracking()
            .Where(s => s.IsActive
                     && !s.BranchName.Contains("דמו")
                     && !s.BranchName.Contains("Pilot"))
            .Select(s => new { s.StoreId, s.ChainId })
            .ToListAsync(ct);

        // storeId → chainId lookup; chainId → store count
        var storeToChain  = storePairs.ToDictionary(x => x.StoreId, x => x.ChainId);
        var storesByChain = storePairs.GroupBy(x => x.ChainId)
                                      .ToDictionary(g => g.Key, g => g.Select(x => x.StoreId).ToHashSet());

        // Prices per store (store_id → count)
        var pricesByStore = await _db.StorePricesLatest.AsNoTracking()
            .GroupBy(sp => sp.StoreId)
            .Select(g => new { StoreId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var priceMap = pricesByStore.ToDictionary(x => x.StoreId, x => x.Count);

        // Promotions per store (active only)
        var promosByStore = await _db.Promotions.AsNoTracking()
            .Where(p => p.IsActive)
            .GroupBy(p => p.StoreId)
            .Select(g => new { StoreId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var promoMap = promosByStore.ToDictionary(x => x.StoreId, x => x.Count);

        // Distinct products per chain: join store_prices_latest → stores → chainId in memory
        // Pull (storeId, productId) pairs for all non-demo stores, then group
        var priceStoreIds = new HashSet<int>(storeToChain.Keys);
        var productsByStore = await _db.StorePricesLatest.AsNoTracking()
            .Where(sp => priceStoreIds.Contains(sp.StoreId))
            .Select(sp => new { sp.StoreId, sp.ProductId })
            .ToListAsync(ct);

        // Group products by chain
        var productCountByChain = productsByStore
            .Where(x => storeToChain.ContainsKey(x.StoreId))
            .GroupBy(x => storeToChain[x.StoreId])
            .ToDictionary(g => g.Key, g => g.Select(x => x.ProductId).Distinct().Count());

        var result = chains.Select(c =>
        {
            var sids = storesByChain.GetValueOrDefault(c.ChainId) ?? [];
            int prices = sids.Sum(sid => priceMap.GetValueOrDefault(sid, 0));
            int promos = sids.Sum(sid => promoMap.GetValueOrDefault(sid, 0));

            return new ChainRegistryEntry(
                c.ChainId,
                c.ChainName,
                c.ChainCode,
                c.ChainType,
                c.SourceType,
                c.Status,
                c.BlockerReason,
                sids.Count,
                productCountByChain.GetValueOrDefault(c.ChainId, 0),
                prices,
                promos,
                c.LastEtlSuccessAt
            );
        })
        .OrderByDescending(x => x.PricesCount)
        .ThenBy(x => x.ChainName)
        .ToList();

        return Ok(result);
    }

    // GET /api/chains/store-coverage-gaps
    // Active stores with no prices are visible in metadata but cannot participate in comparison.
    [HttpGet("store-coverage-gaps")]
    public async Task<IActionResult> GetStoreCoverageGaps(CancellationToken ct = default)
    {
        const string demoHebrew = "\u05d3\u05de\u05d5";

        var pricedStoreIds = _db.StorePricesLatest.AsNoTracking()
            .Select(sp => sp.StoreId)
            .Distinct();

        var missingStores = await _db.Stores.AsNoTracking()
            .Where(s => s.IsActive
                     && !s.BranchName.Contains(demoHebrew)
                     && !s.BranchName.Contains("Pilot")
                     && !pricedStoreIds.Contains(s.StoreId))
            .Join(_db.StoreChains.AsNoTracking(),
                s => s.ChainId,
                c => c.ChainId,
                (s, c) => new MissingStoreCoverageRow(
                    c.ChainId,
                    c.ChainName,
                    c.ChainCode,
                    s.StoreId,
                    s.BranchName,
                    s.City,
                    s.Address,
                    s.BranchCode))
            .OrderBy(x => x.ChainName)
            .ThenBy(x => x.City)
            .ThenBy(x => x.BranchName)
            .ToListAsync(ct);

        var byChain = missingStores
            .GroupBy(s => new { s.ChainId, s.ChainName, s.ChainCode })
            .Select(g => new StoreCoverageGapSummary(
                g.Key.ChainId,
                g.Key.ChainName,
                g.Key.ChainCode,
                g.Count(),
                g.Take(20).ToList()))
            .OrderByDescending(x => x.MissingStoreCount)
            .ThenBy(x => x.ChainName)
            .ToList();

        return Ok(new StoreCoverageGapsResponse(missingStores.Count, byChain));
    }
}

public sealed record ChainRegistryEntry(
    int      ChainId,
    string   ChainName,
    string   ChainCode,
    string   ChainType,
    string?  SourceType,
    string   Status,
    string?  BlockerReason,
    int      StoresCount,
    int      ProductsCount,
    int      PricesCount,
    int      PromotionsCount,
    DateTimeOffset? LastImportAt
);

public sealed record MissingStoreCoverageRow(
    int     ChainId,
    string  ChainName,
    string  ChainCode,
    int     StoreId,
    string  BranchName,
    string  City,
    string? Address,
    string? BranchCode);

public sealed record StoreCoverageGapSummary(
    int ChainId,
    string ChainName,
    string ChainCode,
    int MissingStoreCount,
    IReadOnlyList<MissingStoreCoverageRow> SampleStores);

public sealed record StoreCoverageGapsResponse(
    int TotalMissingStores,
    IReadOnlyList<StoreCoverageGapSummary> Chains);
