using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/profile")]
[Authorize]
public sealed class ProfileController : ControllerBase
{
    private readonly UserManager<AppUser> _users;
    private readonly AppDbContext _db;

    public ProfileController(UserManager<AppUser> users, AppDbContext db)
    {
        _users = users;
        _db = db;
    }

    // ── GET /api/profile ─────────────────────────────────────
    [HttpGet]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
    {
        var userId = Services.MathHelpers.UserIdFromClaims(User);
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return NotFound();

        var vehicleType = await _db.VehicleTypes.AsNoTracking()
            .FirstOrDefaultAsync(v => v.VehicleTypeId == user.VehicleTypeId, ct);

        return Ok(new ProfileResponse(
            UserId:              user.Id,
            Email:               user.Email ?? "",
            DisplayName:         user.DisplayName,
            VehicleTypeId:       user.VehicleTypeId,
            VehicleTypeName:     vehicleType?.VehicleName,
            ShoppingSpeedFactor: user.ShoppingSpeedFactor,
            ValueOfTimePerHour:  user.ValueOfTimePerHour,
            FuelPricePerLiter:   user.FuelPricePerLiter,
            PreferredCity:       user.PreferredCity,
            PreferredCheckout:   user.PreferredCheckout
        ));
    }

    // ── PATCH /api/profile ───────────────────────────────────
    [HttpPatch]
    public async Task<IActionResult> UpdateProfile(
        [FromBody] UpdateProfileRequest req,
        CancellationToken ct)
    {
        var userId = Services.MathHelpers.UserIdFromClaims(User);
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return NotFound();

        if (req.DisplayName is not null)        user.DisplayName         = req.DisplayName;
        if (req.VehicleTypeId.HasValue)         user.VehicleTypeId       = req.VehicleTypeId.Value;
        if (req.ShoppingSpeedFactor.HasValue)   user.ShoppingSpeedFactor = req.ShoppingSpeedFactor.Value;
        if (req.ValueOfTimePerHour.HasValue)    user.ValueOfTimePerHour  = req.ValueOfTimePerHour.Value;
        if (req.FuelPricePerLiter.HasValue)     user.FuelPricePerLiter   = req.FuelPricePerLiter.Value;
        if (req.PreferredCity is not null)       user.PreferredCity       = req.PreferredCity;
        if (req.PreferredCheckout.HasValue)     user.PreferredCheckout   = req.PreferredCheckout.Value;
        if (req.KmPerLiterOverride.HasValue)    user.KmPerLiterOverride  = req.KmPerLiterOverride.Value;

        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded)
            return BadRequest(new { errors = result.Errors.Select(e => e.Description) });

        return await GetProfile(ct);
    }
}

// ── DTOs ─────────────────────────────────────────────────────

public sealed record ProfileResponse(
    int     UserId,
    string  Email,
    string? DisplayName,
    int     VehicleTypeId,
    string? VehicleTypeName,
    double  ShoppingSpeedFactor,
    double  ValueOfTimePerHour,
    double  FuelPricePerLiter,
    string  PreferredCity,
    int     PreferredCheckout);

public sealed record UpdateProfileRequest(
    string? DisplayName         = null,
    int?    VehicleTypeId       = null,
    double? ShoppingSpeedFactor = null,
    double? ValueOfTimePerHour  = null,
    double? FuelPricePerLiter   = null,
    string? PreferredCity       = null,
    int?    PreferredCheckout   = null,
    double? KmPerLiterOverride  = null);
