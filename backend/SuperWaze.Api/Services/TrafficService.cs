using System.Net.Http.Json;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

public sealed class TrafficService
{
    private readonly HttpClient _http;
    private readonly IConfiguration _cfg;
    private readonly TimeService _fallback;

    public TrafficService(HttpClient http, IConfiguration cfg, TimeService fallback) { _http=http; _cfg=cfg; _fallback=fallback; }

    public async Task<double> GetTravelMinutesOneWayAsync(double fromLat, double fromLng, double toLat, double toLng, ScenarioMinutes scenario, DateTimeOffset departureUtc)
    {
        var apiKey = Environment.GetEnvironmentVariable("GOOGLE_DISTANCE_MATRIX_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            double km = MathHelpers.HaversineKm(fromLat, fromLng, toLat, toLng);
            return _fallback.EstimateTravelMinutesOneWay(km, scenario, departureUtc);
        }
        string origins = $"{fromLat},{fromLng}";
        string dests = $"{toLat},{toLng}";
        long departure = departureUtc.ToUnixTimeSeconds();
        var url = $"https://maps.googleapis.com/maps/api/distancematrix/json?origins={origins}&destinations={dests}&departure_time={departure}&key={apiKey}";
        var res = await _http.GetFromJsonAsync<DistanceMatrixResponse>(url);
        var sec = res?.rows?.FirstOrDefault()?.elements?.FirstOrDefault()?.duration_in_traffic?.value
                  ?? res?.rows?.FirstOrDefault()?.elements?.FirstOrDefault()?.duration?.value;
        if (sec is null || sec <= 0)
        {
            double km = MathHelpers.HaversineKm(fromLat, fromLng, toLat, toLng);
            return _fallback.EstimateTravelMinutesOneWay(km, scenario, departureUtc);
        }
        return sec.Value / 60.0;
    }

    public sealed class DistanceMatrixResponse
    {
        public List<Row>? rows { get; set; }
        public sealed class Row { public List<Element>? elements { get; set; } }
        public sealed class Element { public Duration? duration { get; set; } public Duration? duration_in_traffic { get; set; } }
        public sealed class Duration { public int? value { get; set; } }
    }
}
