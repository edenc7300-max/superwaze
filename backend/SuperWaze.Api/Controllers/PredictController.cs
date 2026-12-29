using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/predict")]
[Authorize]
[EnableRateLimiting("predict_nav_20rpm")]
public sealed class PredictController : ControllerBase
{
    private readonly RecommendationService _svc;
    public PredictController(RecommendationService svc)=>_svc=svc;

    [HttpPost]
    public async Task<ActionResult<PredictResponse>> Predict([FromBody] PredictRequest req, CancellationToken ct)
    {
        int userId = MathHelpers.UserIdFromClaims(User);
        return Ok(await _svc.PredictAsync(userId, req, ct));
    }
}
