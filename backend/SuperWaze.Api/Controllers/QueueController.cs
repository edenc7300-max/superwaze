using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Hubs;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/queue")]
[Authorize]
public sealed class QueueController : ControllerBase
{
    private readonly IQueueService _svc;
    private readonly IHubContext<StoreActivityHub> _hub;

    public QueueController(IQueueService svc, IHubContext<StoreActivityHub> hub)
    {
        _svc = svc;
        _hub = hub;
    }

    [HttpPost("report")]
    public async Task<IActionResult> Report([FromBody] QueueReportRequest req, CancellationToken ct)
    {
        int userId = MathHelpers.UserIdFromClaims(User);
        await _svc.SaveQueueReportAsync(userId, req, ct);
        await _hub.Clients.Group($"store:{req.StoreId}")
            .SendAsync("QueueUpdated", new
            {
                storeId = req.StoreId,
                waitLevel = (int)req.WaitLevel,
                actualWaitMin = req.ActualWaitMin,
                reportedAt = DateTimeOffset.UtcNow
            }, ct);
        return Ok(new { ok = true });
    }

    // FIX #14: ArrivalRequest is now in Dtos.cs, not declared inline here
    [HttpPost("arrival")]
    public async Task<IActionResult> Arrival([FromBody] ArrivalRequest req, CancellationToken ct)
    {
        int userId = MathHelpers.UserIdFromClaims(User);
        var report = new QueueReportRequest(req.StoreId, WaitLevel.Short, null);
        await _svc.SaveQueueReportAsync(userId, report, ct);
        await _hub.Clients.Group($"store:{req.StoreId}")
            .SendAsync("QueueUpdated", new
            {
                storeId = req.StoreId,
                waitLevel = (int)WaitLevel.Short,
                actualWaitMin = (double?)null,
                reportedAt = DateTimeOffset.UtcNow
            }, ct);
        return Ok(new { ok = true });
    }

    [HttpGet("status")]
    public async Task<ActionResult<QueuePrediction>> Status([FromQuery] int storeId, CancellationToken ct)
        => Ok(await _svc.GetQueueStatusAsync(storeId, ct));

    [HttpGet("history")]
    public async Task<ActionResult<List<QueueHistoryBucket>>> History(
        [FromQuery] int storeId,
        [FromQuery] int hours = 6,
        CancellationToken ct = default)
        => Ok(await _svc.GetQueueHistoryAsync(storeId, hours, ct));
}
