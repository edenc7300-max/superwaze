using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Dtos;
using System.Globalization;
using System.Text;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/products")]
[Authorize]
public sealed class ProductsController : ControllerBase
{
    private const string DemoHebrew = "\u05d3\u05de\u05d5";

    // Candidate pool for search/suggest. MUST be independent of the requested
    // `limit`: we fetch this many text-matching products, enrich them all with
    // store-coverage, then rank by coverage and take `limit`. Previously the pool
    // was limit*8, so autocomplete (small limit) built a pool of ~8 shortest-named
    // matches \u2014 which excluded high-coverage canonical products and surfaced rare
    // junk-barcode items (e.g. "\u05d1\u05d9\u05e6\u05d9\u05dd"\u2192909090, "\u05d0\u05d5\u05e8\u05d6"\u219216012). A fixed large pool
    // guarantees the widely-stocked product is always considered.
    private const int CandidatePoolSize = 400;

    private readonly AppDbContext _db;

    public ProductsController(AppDbContext db) => _db = db;

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string q,
        [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length < 2)
            return BadRequest(new { error = "Query must be at least 2 characters" });

        if (limit is < 1 or > 100)
            limit = 20;

        var demoStoreIds = await _db.Stores.AsNoTracking()
            .Where(s => s.BranchName.Contains(DemoHebrew) || s.BranchName.Contains("Pilot"))
            .Select(s => s.StoreId)
            .ToListAsync(ct);

        var realPrice = _db.StorePricesLatest.AsNoTracking()
            .Where(sp => !demoStoreIds.Contains(sp.StoreId));

        var search = ProductSearchQuery.From(q);
        if (search.IsBarcode)
        {
            var byBarcode = await _db.Products.AsNoTracking()
                .Where(p => p.Barcode == search.Raw
                         && realPrice.Any(sp => sp.ProductId == p.ProductId))
                .Select(p => new ProductSearchResult(
                    p.ProductId, p.Barcode, p.ProductName,
                    p.Manufacturer, p.IsWeighted, p.IsPrivateLabel, null, 0))
                .FirstOrDefaultAsync(ct);

            if (byBarcode is not null)
                return Ok(new[] { byBarcode });
        }

        var query = _db.Products.AsNoTracking()
            .Where(p => realPrice.Any(sp => sp.ProductId == p.ProductId));
        query = ApplyProductTextFilter(query, search);

        var candidates = await query
            .OrderByDescending(p => EF.Functions.ILike(p.ProductName, $"{search.Raw}%"))
            .ThenByDescending(p => EF.Functions.ILike(p.ProductName, $"% {search.Raw}%"))
            .ThenBy(p => p.ProductName.Length)
            .Take(CandidatePoolSize)
            .Select(p => new ProductSearchResult(
                p.ProductId, p.Barcode, p.ProductName,
                p.Manufacturer, p.IsWeighted, p.IsPrivateLabel, null, 0))
            .ToListAsync(ct);

        // Enrich ALL candidates with store-count, then rank by coverage so common
        // products (sold in many stores) surface before short-named niche items.
        await EnrichWithPricesAsync(candidates, demoStoreIds, ct);
        var results = candidates
            .OrderByDescending(r => MatchTier(r.ProductName, search))
            .ThenByDescending(r => r.StoreCount)
            .ThenByDescending(r => ScoreProduct(r, search))
            .ThenBy(r => r.ProductName.Length)
            .Take(limit)
            .ToList();
        return Ok(results);
    }

    [HttpGet("suggest")]
    [AllowAnonymous]
    public async Task<IActionResult> Suggest(
        [FromQuery] string? q,
        [FromQuery] int limit = 10,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q))
            return Ok(Array.Empty<ProductSearchResult>());

        var search = ProductSearchQuery.From(q);
        if (search.Normalized.Length == 0)
            return Ok(Array.Empty<ProductSearchResult>());

        if (limit is < 1 or > 20)
            limit = 10;

        var realProductIds = _db.StorePricesLatest.AsNoTracking()
            .Where(sp => _db.Stores.AsNoTracking().Any(s =>
                s.StoreId == sp.StoreId
                && s.IsActive
                && !s.BranchName.Contains(DemoHebrew)
                && !s.BranchName.Contains("Pilot")))
            .Select(sp => sp.ProductId);

        var query = _db.Products.AsNoTracking()
            .Where(p => realProductIds.Contains(p.ProductId));
        query = ApplyProductTextFilter(query, search);

        var candidates = await query
            .OrderByDescending(p => EF.Functions.ILike(p.ProductName, $"{search.Raw}%"))
            .ThenByDescending(p => EF.Functions.ILike(p.ProductName, $"% {search.Raw}%"))
            .ThenBy(p => p.ProductName.Length)
            .Take(CandidatePoolSize)
            .Select(p => new ProductSearchResult(
                p.ProductId, p.Barcode, p.ProductName,
                p.Manufacturer, p.IsWeighted, p.IsPrivateLabel, null, 0))
            .ToListAsync(ct);

        // Enrich ALL candidates (demo/Pilot excluded from counts), then rank by
        // coverage so common products surface first instead of short-named
        // single-store niche items.
        var demoStoreIds = await _db.Stores.AsNoTracking()
            .Where(s => s.BranchName.Contains(DemoHebrew) || s.BranchName.Contains("Pilot"))
            .Select(s => s.StoreId)
            .ToListAsync(ct);
        await EnrichWithPricesAsync(candidates, demoStoreIds, ct);

        var results = candidates
            .OrderByDescending(r => MatchTier(r.ProductName, search))
            .ThenByDescending(r => r.StoreCount)
            .ThenByDescending(r => ScoreProduct(r, search))
            .ThenBy(r => r.ProductName.Length)
            .Take(limit)
            .ToList();
        return Ok(results);
    }

    [HttpGet("catalog")]
    [AllowAnonymous]
    public async Task<IActionResult> Catalog(
        [FromQuery] string? q = null,
        [FromQuery] int? chainId = null,
        [FromQuery] string? city = null,
        [FromQuery] bool hasPrice = true,
        [FromQuery] bool hasPromo = false,
        [FromQuery] decimal? minPrice = null,
        [FromQuery] decimal? maxPrice = null,
        [FromQuery] int? categoryId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 24,
        CancellationToken ct = default)
    {
        if (page < 1) page = 1;
        if (pageSize is < 1 or > 100) pageSize = 24;

        var query = _db.Products.AsNoTracking().AsQueryable();
        ProductSearchQuery? search = null;

        if (categoryId.HasValue)
            query = query.Where(p => p.CategoryId == categoryId.Value);

        if (!string.IsNullOrWhiteSpace(q))
        {
            search = ProductSearchQuery.From(q);
            query = ApplyProductTextFilter(query, search);
        }

        IQueryable<Domain.StorePriceLatest> pricesQ = _db.StorePricesLatest.AsNoTracking()
            .Where(sp => _db.Stores.AsNoTracking().Any(s =>
                s.StoreId == sp.StoreId
                && s.IsActive
                && !s.BranchName.Contains(DemoHebrew)
                && !s.BranchName.Contains("Pilot")));
        if (chainId.HasValue || !string.IsNullOrWhiteSpace(city))
        {
            var storeQ = _db.Stores.AsNoTracking()
                .Where(s => s.IsActive
                         && !s.BranchName.Contains(DemoHebrew)
                         && !s.BranchName.Contains("Pilot"));
            if (chainId.HasValue) storeQ = storeQ.Where(s => s.ChainId == chainId.Value);
            if (!string.IsNullOrWhiteSpace(city)) storeQ = storeQ.Where(s => s.City == city);
            var filteredStoreIds = storeQ.Select(s => s.StoreId);
            pricesQ = pricesQ.Where(sp => filteredStoreIds.Contains(sp.StoreId));
        }

        if (hasPrice)
            query = query.Where(p => pricesQ.Any(sp => sp.ProductId == p.ProductId));

        if (minPrice.HasValue)
            query = query.Where(p =>
                pricesQ.Where(sp => sp.ProductId == p.ProductId).Any(sp => sp.Price >= minPrice.Value));
        if (maxPrice.HasValue)
            query = query.Where(p =>
                pricesQ.Where(sp => sp.ProductId == p.ProductId).Any(sp => sp.Price <= maxPrice.Value));

        if (hasPromo)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var activePromos = _db.Promotions.AsNoTracking()
                .Where(pr => pr.IsActive && pr.ProductId != null
                          && (pr.StartDate == null || pr.StartDate <= today)
                          && (pr.EndDate == null || pr.EndDate >= today));
            query = query.Where(p => activePromos.Any(pr => pr.ProductId == p.ProductId));
        }

        var total = await query.CountAsync(ct);

        var ordered = search is null
            ? query.OrderBy(p => p.ProductName)
            : query
                .OrderByDescending(p => EF.Functions.ILike(p.ProductName, $"{search.Raw}%"))
                .ThenByDescending(p => EF.Functions.ILike(p.ProductName, $"% {search.Raw}%"))
                .ThenBy(p => p.ProductName.Length);

        var products = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new ProductSearchResult(
                p.ProductId, p.Barcode, p.ProductName,
                p.Manufacturer, p.IsWeighted, p.IsPrivateLabel, null, 0))
            .ToListAsync(ct);

        if (search is not null)
        {
            products = products
                .OrderByDescending(p => ScoreProduct(p, search))
                .ThenBy(p => p.ProductName.Length)
                .ToList();
        }

        var demoStoreIds = await _db.Stores.AsNoTracking()
            .Where(s => s.BranchName.Contains(DemoHebrew) || s.BranchName.Contains("Pilot"))
            .Select(s => s.StoreId)
            .ToListAsync(ct);

        await EnrichWithPricesAsync(products, demoStoreIds, ct);

        return Ok(new CatalogPage(
            total, page, pageSize,
            (int)Math.Ceiling((double)total / pageSize),
            products));
    }

    [HttpGet("{productId:int}")]
    public async Task<IActionResult> GetById(int productId, CancellationToken ct)
    {
        var p = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ProductId == productId, ct);

        if (p is null) return NotFound();

        return Ok(new ProductSearchResult(
            p.ProductId, p.Barcode, p.ProductName,
            p.Manufacturer, p.IsWeighted, p.IsPrivateLabel));
    }

    [HttpGet("{productId:int}/prices")]
    public async Task<IActionResult> GetPrices(
        int productId,
        [FromQuery] string? city = null,
        [FromQuery] int limit = 30,
        CancellationToken ct = default)
    {
        if (limit is < 1 or > 200) limit = 30;

        var product = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product is null) return NotFound();

        var rows = await _db.StorePricesLatest.AsNoTracking()
            .Where(sp => sp.ProductId == productId)
            .Join(_db.Stores.AsNoTracking()
                    .Where(s => s.IsActive
                             && !s.BranchName.Contains(DemoHebrew)
                             && !s.BranchName.Contains("Pilot")
                             && (city == null || city == "" || s.City == city)),
                  sp => sp.StoreId, s => s.StoreId,
                  (sp, s) => new { s.StoreId, s.City, s.BranchName, s.Address, s.ChainId, sp.Price, sp.PriceUpdateDate })
            .Join(_db.StoreChains.AsNoTracking(),
                  x => x.ChainId, c => c.ChainId,
                  (x, c) => new StorePriceRow(
                      x.StoreId, c.ChainName, x.BranchName, x.City, x.Price, x.PriceUpdateDate, x.Address, null))
            .ToListAsync(ct);

        var info = new ProductSearchResult(
            product.ProductId, product.Barcode, product.ProductName,
            product.Manufacturer, product.IsWeighted, product.IsPrivateLabel);

        if (rows.Count == 0)
            return Ok(new ProductPricesResponse(info, product.Unit, 0, null, null, null, null, null, null, [], []));

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var promoByStore = await _db.Promotions.AsNoTracking()
            .Where(p => p.ProductId == productId && p.IsActive
                     && (p.StartDate == null || p.StartDate <= today)
                     && (p.EndDate == null || p.EndDate >= today)
                     && p.Description != null)
            .GroupBy(p => p.StoreId)
            .Select(g => new { StoreId = g.Key, Desc = g.Max(x => x.Description) })
            .ToDictionaryAsync(x => x.StoreId, x => x.Desc, ct);

        if (promoByStore.Count > 0)
            rows = rows.Select(r => promoByStore.TryGetValue(r.StoreId, out var d)
                ? r with { PromoDescription = d } : r).ToList();

        var ordered = rows.OrderBy(r => r.Price).ToList();
        decimal min = ordered.First().Price;
        decimal max = ordered.Last().Price;
        decimal avg = decimal.Round(rows.Average(r => r.Price), 2);
        decimal gapAmt = decimal.Round(max - min, 2);
        decimal gapPct = min > 0 ? decimal.Round((max - min) / min * 100m, 1) : 0m;
        var cheapest = ordered.First();

        var byChain = rows
            .GroupBy(r => r.ChainName)
            .Select(g => new ChainPriceSummary(
                g.Key,
                decimal.Round(g.Min(x => x.Price), 2),
                decimal.Round(g.Max(x => x.Price), 2),
                g.Count()))
            .OrderBy(c => c.MinPrice)
            .ToList();

        return Ok(new ProductPricesResponse(
            info,
            product.Unit,
            rows.Count,
            min, max, avg,
            gapAmt, gapPct,
            cheapest,
            byChain,
            ordered.Take(limit).ToList()));
    }

    private static IQueryable<Domain.Product> ApplyProductTextFilter(
        IQueryable<Domain.Product> query,
        ProductSearchQuery search)
    {
        if (search.RawTerms.Count == 0)
        {
            return query.Where(p =>
                EF.Functions.ILike(p.ProductName, $"%{search.Raw}%")
                || (p.Manufacturer != null && EF.Functions.ILike(p.Manufacturer, $"%{search.Raw}%"))
                || EF.Functions.ILike(p.Barcode, $"{search.Raw}%"));
        }

        foreach (var term in search.RawTerms.Take(5))
        {
            var t = term;
            query = query.Where(p =>
                EF.Functions.ILike(p.ProductName, $"%{t}%")
                || (p.Manufacturer != null && EF.Functions.ILike(p.Manufacturer, $"%{t}%"))
                || EF.Functions.ILike(p.Barcode, $"{t}%"));
        }

        return query;
    }

    // Coarse relevance tier of a product NAME vs the query, used as the PRIMARY
    // ranking key (coverage is secondary). This stops a high-coverage but off-topic
    // product from winning: e.g. for "חלב" a chocolate bar named "כיף כף חלב" (term is
    // a trailing modifier) must rank below real milk "חלב 3%..." (term is the head noun).
    // In Hebrew grocery names the head noun comes first, so "starts-with" is the strong signal.
    private static int MatchTier(string productName, ProductSearchQuery search)
    {
        var name = NormalizeForSearch(productName);
        var q = search.Normalized;
        if (q.Length == 0) return 0;
        // NOTE: deliberately no separate "exact name" tier. A product literally named
        // just "ביצים"/"קפה" is usually a rare 2-3 store generic entry; lumping it into
        // the prefix tier lets coverage demote it below the canonical high-coverage item.
        if (name.StartsWith(q, StringComparison.Ordinal)) return 3;     // head noun (e.g. "חלב 3%...")
        if (name.Contains($" {q}", StringComparison.Ordinal)) return 2; // later word / modifier
        if (name.Contains(q, StringComparison.Ordinal)) return 1;       // substring
        return 0;                                                        // matched only via manufacturer/barcode/terms
    }

    private static int ScoreProduct(ProductSearchResult product, ProductSearchQuery search)
    {
        var name = NormalizeForSearch(product.ProductName);
        var manufacturer = NormalizeForSearch(product.Manufacturer ?? "");
        var haystack = string.IsNullOrWhiteSpace(manufacturer) ? name : $"{name} {manufacturer}";
        var nameTerms = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var score = 0;

        if (product.Barcode == search.Raw) score += 1000;
        if (name == search.Normalized) score += 500;
        if (name.StartsWith(search.Normalized, StringComparison.Ordinal)) score += 220;
        if (name.Contains($" {search.Normalized}", StringComparison.Ordinal)) score += 160;
        if (name.Contains(search.Normalized, StringComparison.Ordinal)) score += 120;
        if (!string.IsNullOrWhiteSpace(manufacturer) && manufacturer.Contains(search.Normalized, StringComparison.Ordinal)) score += 80;

        foreach (var term in search.Terms)
        {
            if (nameTerms.Contains(term)) score += 30;
            else if (haystack.Contains(term, StringComparison.Ordinal)) score += 12;
        }

        if (product.IsPrivateLabel) score -= 10;
        return score;
    }

    internal static string NormalizeForSearch(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";

        var normalized = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        var previousWasSpace = true;

        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;

            var mapped = c switch
            {
                '\u05e3' => '\u05e4',
                '\u05da' => '\u05db',
                '\u05dd' => '\u05de',
                '\u05df' => '\u05e0',
                '\u05e5' => '\u05e6',
                '"' or '\'' or '`' or '\u05f3' or '\u05f4' => ' ',
                _ => c
            };

            if (char.IsLetterOrDigit(mapped) || mapped == '%')
            {
                sb.Append(mapped);
                previousWasSpace = false;
            }
            else if (!previousWasSpace)
            {
                sb.Append(' ');
                previousWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private async Task EnrichWithPricesAsync(
        List<ProductSearchResult> results, List<int> demoStoreIds, CancellationToken ct)
    {
        if (results.Count == 0) return;
        var ids = results.Select(r => r.ProductId).ToList();
        var agg = await _db.StorePricesLatest.AsNoTracking()
            .Where(sp => ids.Contains(sp.ProductId) && !demoStoreIds.Contains(sp.StoreId))
            .GroupBy(sp => sp.ProductId)
            .Select(g => new { ProductId = g.Key, Min = g.Min(x => x.Price), Count = g.Count() })
            .ToListAsync(ct);
        var map = agg.ToDictionary(a => a.ProductId, a => (a.Min, a.Count));
        for (int i = 0; i < results.Count; i++)
            if (map.TryGetValue(results[i].ProductId, out var v))
                results[i] = results[i] with { MinPrice = v.Min, StoreCount = v.Count };
    }
}

internal sealed record ProductSearchQuery(
    string Raw,
    string Normalized,
    IReadOnlyList<string> RawTerms,
    IReadOnlyList<string> Terms,
    bool IsBarcode)
{
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "\u05de\u05d5\u05e6\u05e8",
        "\u05de\u05d1\u05e6\u05e2",
        "\u05d7\u05d3\u05e9",
        "\u05de\u05d0\u05e8\u05d6",
        "\u05d9\u05d7\u05d9\u05d3\u05d4",
        "\u05d0\u05e8\u05d9\u05d6\u05d4",
        "\u05e4\u05e8\u05d9\u05de\u05d9\u05d5\u05dd"
    };

    public static ProductSearchQuery From(string value)
    {
        var raw = value.Trim();
        var normalized = ProductsController.NormalizeForSearch(raw);
        var rawTerms = raw
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 1)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var terms = normalized
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 1 && !StopWords.Contains(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new ProductSearchQuery(raw, normalized, rawTerms, terms, raw.All(char.IsDigit) && raw.Length >= 5);
    }
}

public sealed record ProductSearchResult(
    int     ProductId,
    string  Barcode,
    string  ProductName,
    string? Manufacturer,
    bool    IsWeighted,
    bool    IsPrivateLabel,
    decimal? MinPrice  = null,
    int      StoreCount = 0);

public sealed record StorePriceRow(
    int      StoreId,
    string   ChainName,
    string   BranchName,
    string   City,
    decimal  Price,
    DateOnly? PriceUpdateDate,
    string?  Address = null,
    string?  PromoDescription = null);

public sealed record ChainPriceSummary(
    string  ChainName,
    decimal MinPrice,
    decimal MaxPrice,
    int     StoreCount);

public sealed record ProductPricesResponse(
    ProductSearchResult Product,
    string              Unit,
    int                 StoreCount,
    decimal?            MinPrice,
    decimal?            MaxPrice,
    decimal?            AvgPrice,
    decimal?            GapAmount,
    decimal?            GapPct,
    StorePriceRow?      Cheapest,
    IReadOnlyList<ChainPriceSummary> ByChain,
    IReadOnlyList<StorePriceRow>     Stores);
