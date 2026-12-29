using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/navigation")]
[Authorize]
[EnableRateLimiting("predict_nav_20rpm")]
public sealed class NavigationController : ControllerBase
{
    private readonly NavigationPlanService _svc;
    public NavigationController(NavigationPlanService svc)=>_svc=svc;

    [HttpGet]
    public async Task<ActionResult<NavigationResponse>> Get([FromQuery] int storeId, [FromQuery] int listId, CancellationToken ct)
    {
        int userId = MathHelpers.UserIdFromClaims(User);
        return Ok(await _svc.BuildPlanAsync(storeId, userId, listId, ct));
    }
}
