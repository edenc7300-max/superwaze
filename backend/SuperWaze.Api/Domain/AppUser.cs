using Microsoft.AspNetCore.Identity;

namespace SuperWaze.Api.Domain;

public sealed class AppUser : IdentityUser<int>
{
    public string? DisplayName  { get; set; }
    public double? HomeLatitude  { get; set; }
    public double? HomeLongitude { get; set; }

    // 3NF fix: VehicleTypeId is FK to vehicle_types table.
    // KmPerLiterOverride is NULL → use vehicle_types.default_l_per_100km.
    public int    VehicleTypeId        { get; set; } = 1;  // V19: was 0 → FK error on register
    public double? KmPerLiterOverride  { get; set; }  // NULL = use vehicle default

    public double FuelPricePerLiter     { get; set; } = 6.78;
    public double ValueOfTimePerHour    { get; set; } = 60.0;
    public double ShoppingSpeedFactor   { get; set; } = 1.0;
    public int    PreferredCheckout     { get; set; } = 2;
    public string PreferredCity         { get; set; } = "";
    // V014: user asks to apply their personal clubs discounts in basket comparison
    public bool   ApplyClubsDiscounts   { get; set; } = false;
}
