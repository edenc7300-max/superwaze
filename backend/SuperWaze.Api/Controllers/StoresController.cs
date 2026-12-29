using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using System.Text.Json;
using SuperWaze.Api.Data;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/stores")]
[Authorize]
public sealed class StoresController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IDistributedCache _cache;
    public StoresController(AppDbContext db, IDistributedCache cache){_db=db; _cache=cache;}
    private const string DemoHebrew = "\u05d3\u05de\u05d5";

    [HttpGet("cities")]
    public async Task<IActionResult> GetCities(CancellationToken ct = default)
    {
        const string key = "stores:cities:v2";
        var cached = await _cache.GetStringAsync(key, ct);
        if (!string.IsNullOrWhiteSpace(cached)) return Content(cached, "application/json");

        var candidates = await _db.Stores.AsNoTracking()
            .Where(s => s.IsActive && s.City != null && s.City != ""
                     && !s.BranchName.Contains(DemoHebrew)
                     && !s.BranchName.Contains("Pilot"))
            .GroupBy(s => s.City)
            .Select(g => new { city = g.Key, count = g.Count() })
            .OrderByDescending(x => x.count)
            .ToListAsync(ct);

        var cities = candidates
            .Where(x => IsRealHebrewCity(x.city))
            .ToList();

        var json = JsonSerializer.Serialize(cities);
        await _cache.SetStringAsync(key, json, new DistributedCacheEntryOptions
            { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) }, ct);
        return Content(json, "application/json");
    }

    // Resolve the nearest real city to a GPS coordinate, so the client can scope
    // /predict to a single city (clean UX + avoids the all-stores slow path).
    [HttpGet("nearest-city")]
    public async Task<IActionResult> NearestCity([FromQuery] double lat, [FromQuery] double lng, CancellationToken ct = default)
    {
        var stores = await _db.Stores.AsNoTracking()
            .Where(s => s.IsActive && s.Latitude != null && s.Longitude != null
                     && s.City != null && s.City != ""
                     && !s.BranchName.Contains(DemoHebrew) && !s.BranchName.Contains("Pilot"))
            .Select(s => new { s.City, s.Latitude, s.Longitude })
            .ToListAsync(ct);

        var nearest = stores
            .Where(s => IsRealHebrewCity(s.City))
            .OrderBy(s => (s.Latitude!.Value - lat) * (s.Latitude!.Value - lat)
                        + (s.Longitude!.Value - lng) * (s.Longitude!.Value - lng))
            .Select(s => s.City)
            .FirstOrDefault();

        return Ok(new { city = nearest });
    }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? city = null, CancellationToken ct = default)
    {
        string key = $"stores:{city ?? "all"}";
        var cached = await _cache.GetStringAsync(key, ct);
        if(!string.IsNullOrWhiteSpace(cached)) return Content(cached, "application/json");

        var query = _db.Stores.AsNoTracking()
            .Where(s => s.IsActive
                     && !s.BranchName.Contains(DemoHebrew)
                     && !s.BranchName.Contains("Pilot"));
        if (!string.IsNullOrWhiteSpace(city) && IsRealHebrewCity(city))
            query = query.Where(s => s.City == city);

        var stores = await query
            .Join(_db.StoreChains.AsNoTracking(), s=>s.ChainId, c=>c.ChainId,
                (s,c)=> new { s.StoreId, ChainName=c.ChainName, ChainCode=c.ChainCode, s.BranchName, s.City, s.Address, s.BranchCode, s.Latitude, s.Longitude })
            .ToListAsync(ct);

        var json = JsonSerializer.Serialize(stores);
        await _cache.SetStringAsync(key, json, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15) }, ct);
        return Content(json, "application/json");
    }

    private static bool IsRealHebrewCity(string? city)
    {
        if (string.IsNullOrWhiteSpace(city)) return false;
        var trimmed = city.Trim();
        if (trimmed.Length <= 1) return false;
        return trimmed.Any(c => c is >= '\u05d0' and <= '\u05ea');
    }
}

