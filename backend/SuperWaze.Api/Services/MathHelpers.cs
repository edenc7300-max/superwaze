using System.Security.Claims;

namespace SuperWaze.Api.Services;

public static class MathHelpers
{
    public static int UserIdFromClaims(ClaimsPrincipal user)
    {
        var id = user.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(id) || !int.TryParse(id, out int uid))
            throw new UnauthorizedAccessException("Missing user identity.");
        return uid;
    }

    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        double dLat = (lat2 - lat1) * Math.PI / 180.0;
        double dLon = (lon2 - lon1) * Math.PI / 180.0;
        double a = Math.Sin(dLat/2)*Math.Sin(dLat/2)
                 + Math.Cos(lat1*Math.PI/180.0)*Math.Cos(lat2*Math.PI/180.0)
                 * Math.Sin(dLon/2)*Math.Sin(dLon/2);
        return R * 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1-a));
    }
}
