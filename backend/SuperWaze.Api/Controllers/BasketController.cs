using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/basket")]
[Authorize]
public sealed class BasketController : ControllerBase
{
    private readonly BasketService _svc;

    public BasketController(BasketService svc) => _svc = svc;

    /// <summary>
    /// מחשב עלות סל עם מבצעים לסניף ספציפי.
    /// GET /api/basket?storeId=5&listId=10
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<BasketDetailResponse>> Get(
        [FromQuery] int storeId,
        [FromQuery] int listId,
        [FromQuery] bool member = false,
        CancellationToken ct = default)
    {
        var result = await _svc.CalcBasketAsync(storeId, listId, member, ct);

        var promoItems = result.PromoDetails
            .OrderByDescending(d => d.Savings)
            .Take(10)
            .Select(d => new PromoItemDto(d.ProductName, d.Savings, d.PromoDescription))
            .ToList();

        return Ok(new BasketDetailResponse(
            storeId,
            result.BasketCost,
            result.BasketCost + result.Savings,  // Regular price
            result.Savings,
            result.Covered,
            result.Missing,
            promoItems));
    }
}
