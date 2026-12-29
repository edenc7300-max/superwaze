using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Middleware;

namespace SuperWaze.Api.Services;

public sealed class JwtTokenService
{
    private readonly IConfiguration _cfg;
    private readonly UserManager<AppUser> _users;
    private readonly AppDbContext _db;

    public JwtTokenService(IConfiguration cfg, UserManager<AppUser> users, AppDbContext db)
    {
        _cfg = cfg;
        _users = users;
        _db = db;
    }

    public async Task<AuthResponse> IssueTokensAsync(AppUser user)
    {
        string key = _cfg["Jwt:Key"] ?? throw new DomainValidationException("JWT key missing.");
        string issuer = _cfg["Jwt:Issuer"] ?? "superwaze";
        string audience = _cfg["Jwt:Audience"] ?? "superwaze-client";
        int minutes = _cfg.GetValue<int>("Jwt:AccessTokenMinutes", 30);
        int refreshDays = _cfg.GetValue<int>("Jwt:RefreshTokenDays", 14);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email ?? ""),
            new(ClaimTypes.Name, user.DisplayName ?? user.UserName ?? "")
        };

        var creds = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);

        // FIX: JwtSecurityToken.expires expects DateTime?, not DateTimeOffset
        var expires = DateTime.UtcNow.AddMinutes(minutes);
        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer, audience, claims, expires: expires, signingCredentials: creds);
        string access = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(jwt);

        string refreshPlain = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        string refreshHash = Hash(refreshPlain);

        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshHash,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(refreshDays),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await _db.SaveChangesAsync();

        return new AuthResponse(access, refreshPlain, (int)TimeSpan.FromMinutes(minutes).TotalSeconds);
    }

    // FIX #2: was synchronous FirstOrDefault → causes deadlock under load
    public async Task<AuthResponse> RefreshAsync(string refreshToken)
    {
        string hash = Hash(refreshToken);

        var rt = await _db.RefreshTokens
            .FirstOrDefaultAsync(t => t.TokenHash == hash);

        if (rt is null || rt.RevokedAt is not null || rt.ExpiresAt < DateTimeOffset.UtcNow)
            throw new UnauthorizedAccessException("Invalid refresh token.");

        var user = await _users.FindByIdAsync(rt.UserId.ToString());
        if (user is null) throw new UnauthorizedAccessException("User not found.");

        rt.RevokedAt = DateTimeOffset.UtcNow;
        var newTokens = await IssueTokensAsync(user);
        rt.ReplacedByTokenHash = Hash(newTokens.RefreshToken);
        await _db.SaveChangesAsync();

        return newTokens;
    }

    // FIX #5: refresh token as HttpOnly cookie — not readable by JavaScript
    public static void SetRefreshCookie(HttpResponse response, string refreshToken, int refreshDays)
    {
        response.Cookies.Append("sw_refresh", refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Expires = DateTimeOffset.UtcNow.AddDays(refreshDays),
            Path = "/api/auth/refresh"
        });
    }

    public static string? ReadRefreshCookie(HttpRequest request)
        => request.Cookies.TryGetValue("sw_refresh", out var v) ? v : null;

    private static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
