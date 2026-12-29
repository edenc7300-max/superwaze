using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using System.Security.Claims;

namespace SuperWaze.Api.Controllers;

/// <summary>
/// V014: User club / loyalty card management.
/// All discounts created here are DiscountSource="user_defined" — never official.
/// </summary>
[ApiController]
[Route("api/clubs")]
[Authorize]
public sealed class ClubsController : ControllerBase
{
    private readonly AppDbContext _db;

    public ClubsController(AppDbContext db) => _db = db;

    // ── GET /api/clubs ────────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var userId = GetUserId();

        var clubs = await _db.UserClubs.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.IsActive)
            .ThenByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        var chainIds = clubs
            .Where(c => c.ChainId.HasValue)
            .Select(c => c.ChainId!.Value)
            .Distinct()
            .ToList();

        var chainNames = chainIds.Count > 0
            ? await _db.StoreChains.AsNoTracking()
                .Where(c => chainIds.Contains(c.ChainId))
                .ToDictionaryAsync(c => c.ChainId, c => c.ChainName, ct)
            : new Dictionary<int, string>();

        return Ok(clubs.Select(c => ToDto(c, chainNames)).ToList());
    }

    // ── POST /api/clubs ───────────────────────────────────────
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateClubRequest req, CancellationToken ct)
    {
        var userId = GetUserId();

        if (string.IsNullOrWhiteSpace(req.ClubName))
            return BadRequest(new { error = "שם המועדון הוא שדה חובה" });

        if (req.DiscountPct == null && req.DiscountFixed == null)
            return BadRequest(new { error = "נדרש אחוז הנחה או סכום הנחה קבוע" });

        if (req.DiscountPct is <= 0 or > 50)
            return BadRequest(new { error = "אחוז ההנחה חייב להיות בין 0.01 ל-50" });

        if (req.DiscountFixed is <= 0)
            return BadRequest(new { error = "סכום ההנחה הקבוע חייב להיות חיובי" });

        var club = new UserClub
        {
            UserId          = userId,
            ChainId         = req.ChainId,
            ClubName        = req.ClubName.Trim(),
            DiscountPct     = req.DiscountPct,
            DiscountFixed   = req.DiscountFixed,
            MinBasketAmount = req.MinBasketAmount,
            DiscountSource  = "user_defined",
            Notes           = req.Notes?.Trim(),
            IsActive        = true,
            ValidFrom       = req.ValidFrom,
            ValidTo         = req.ValidTo,
            CreatedAt       = DateTimeOffset.UtcNow,
        };

        _db.UserClubs.Add(club);
        await _db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(List), ToDto(club, new Dictionary<int, string>()));
    }

    // ── DELETE /api/clubs/{clubId} ────────────────────────────
    [HttpDelete("{clubId:int}")]
    public async Task<IActionResult> Delete(int clubId, CancellationToken ct)
    {
        var userId = GetUserId();
        var club = await _db.UserClubs
            .FirstOrDefaultAsync(c => c.ClubId == clubId && c.UserId == userId, ct);
        if (club is null) return NotFound();

        _db.UserClubs.Remove(club);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── PATCH /api/clubs/{clubId}/toggle ─────────────────────
    [HttpPatch("{clubId:int}/toggle")]
    public async Task<IActionResult> Toggle(int clubId, CancellationToken ct)
    {
        var userId = GetUserId();
        var club = await _db.UserClubs
            .FirstOrDefaultAsync(c => c.ClubId == clubId && c.UserId == userId, ct);
        if (club is null) return NotFound();

        club.IsActive = !club.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { clubId = club.ClubId, isActive = club.IsActive });
    }

    private int GetUserId() =>
        int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    private static ClubDto ToDto(UserClub c, Dictionary<int, string> chainNames) =>
        new(c.ClubId,
            c.ChainId,
            c.ChainId.HasValue ? chainNames.GetValueOrDefault(c.ChainId.Value) : null,
            c.ClubName,
            c.DiscountPct,
            c.DiscountFixed,
            c.MinBasketAmount,
            c.DiscountSource,
            c.Notes,
            c.IsActive,
            c.ValidFrom,
            c.ValidTo,
            c.CreatedAt);
}
