using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
[EnableRateLimiting("auth_5rpm")]
public sealed class AuthController : ControllerBase
{
    private readonly UserManager<AppUser> _users;
    private readonly SignInManager<AppUser> _signIn;
    private readonly JwtTokenService _tokens;
    private readonly IConfiguration _cfg;
    private readonly Data.AppDbContext _db;  // V19

    public AuthController(
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        JwtTokenService tokens,
        IConfiguration cfg,
        Data.AppDbContext db)
    {
        _users = users;
        _signIn = signIn;
        _tokens = tokens;
        _cfg = cfg;
        _db = db;
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest req)
    {
        var user = new AppUser
        {
            UserName = req.Email,
            Email = req.Email,
            DisplayName = req.DisplayName ?? req.Email
        };
        var res = await _users.CreateAsync(user, req.Password);
        if (!res.Succeeded)
            return BadRequest(new { errors = res.Errors.Select(e => e.Description).ToArray() });

        // V19: יצירת רשימת קניות ברירת מחדל למשתמש חדש
        _db.ShoppingLists.Add(new ShoppingList { UserId = user.Id, ListName = "הרשימה שלי" });
        await _db.SaveChangesAsync();

        var tokens = await _tokens.IssueTokensAsync(user);
        SetRefreshCookie(tokens.RefreshToken);
        // FIX #5: don't send refresh token in body — only in HttpOnly cookie
        return Ok(tokens with { RefreshToken = "" });
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest req)
    {
        var user = await _users.FindByEmailAsync(req.Email);
        if (user is null) return Unauthorized();

        var ok = await _signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (!ok.Succeeded) return Unauthorized();

        var tokens = await _tokens.IssueTokensAsync(user);
        SetRefreshCookie(tokens.RefreshToken);
        return Ok(tokens with { RefreshToken = "" });
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh()
    {
        // FIX #5: read refresh token from HttpOnly cookie, not request body
        var refreshToken = JwtTokenService.ReadRefreshCookie(Request);
        if (string.IsNullOrWhiteSpace(refreshToken))
            return Unauthorized();

        var tokens = await _tokens.RefreshAsync(refreshToken);
        SetRefreshCookie(tokens.RefreshToken);
        return Ok(tokens with { RefreshToken = "" });
    }

    [HttpPost("logout")]
    [Authorize]
    public IActionResult Logout()
    {
        Response.Cookies.Delete("sw_refresh", new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/api/auth/refresh"
        });
        return Ok(new { ok = true });
    }

    private void SetRefreshCookie(string refreshToken)
    {
        int refreshDays = _cfg.GetValue<int>("Jwt:RefreshTokenDays", 14);
        JwtTokenService.SetRefreshCookie(Response, refreshToken, refreshDays);
    }
}
