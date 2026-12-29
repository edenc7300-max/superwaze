using System.Text;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Formatting.Compact;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Hubs;
using SuperWaze.Api.Middleware;
using SuperWaze.Api.Services;
using SuperWaze.Api.Services.QueueModel;
using SuperWaze.Api.Validation;

// ── Serilog bootstrap — נתפוס שגיאות אפילו לפני שה-Host עולה ──
Log.Logger = new LoggerConfiguration()
    .Enrich.FromLogContext()
    .WriteTo.Console(new RenderedCompactJsonFormatter())
    .WriteTo.File(new RenderedCompactJsonFormatter(), "logs/superwaze.ndjson", rollingInterval: RollingInterval.Day)
    .CreateLogger();

try
{

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();

// ══════════════════════════════════════════════════════════
//  1. Configuration — סודות מ-ENV (עדיף על hardcoded)
// ══════════════════════════════════════════════════════════
string? pg = Environment.GetEnvironmentVariable("SUPERWAZE_POSTGRES");
if (!string.IsNullOrWhiteSpace(pg)) builder.Configuration["ConnectionStrings:Postgres"] = pg;

string? jwtKey = Environment.GetEnvironmentVariable("SUPERWAZE_JWT_KEY");
if (!string.IsNullOrWhiteSpace(jwtKey)) builder.Configuration["Jwt:Key"] = jwtKey;

string? redis = Environment.GetEnvironmentVariable("SUPERWAZE_REDIS");
if (!string.IsNullOrWhiteSpace(redis))
{
    builder.Configuration["Redis:ConnectionString"] = redis;
    builder.Configuration["Redis:Enabled"] = "true";
}

// ══════════════════════════════════════════════════════════
//  2. ASP.NET Core foundations
// ══════════════════════════════════════════════════════════
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// ══════════════════════════════════════════════════════════
//  3. Database — PostgreSQL + EF Core + snake_case naming
// ══════════════════════════════════════════════════════════
var postgresConn = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException(
        "חסר Connection String ל-Postgres. הגדר ConnectionStrings:Postgres ב-appsettings או SUPERWAZE_POSTGRES ב-ENV.");

builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseNpgsql(postgresConn)
       .UseSnakeCaseNamingConvention());  // ProductName → product_name, StoreId → store_id

// ══════════════════════════════════════════════════════════
//  4. Identity — ניהול משתמשים וסיסמאות
// ══════════════════════════════════════════════════════════
builder.Services.AddIdentity<AppUser, IdentityRole<int>>(opt =>
{
    opt.Password.RequiredLength = 8;
    opt.Password.RequireDigit = true;
    opt.Password.RequireNonAlphanumeric = false;
    opt.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// ══════════════════════════════════════════════════════════
//  5. JWT Authentication — Access Token + Refresh Cookie
// ══════════════════════════════════════════════════════════
var jwtSection = builder.Configuration.GetSection("Jwt");
var issuer    = jwtSection["Issuer"]  ?? "superwaze";
var audience  = jwtSection["Audience"] ?? "superwaze-client";
var key       = jwtSection["Key"]     ?? "DEV_ONLY_CHANGE_ME";
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));

if (key == "DEV_ONLY_CHANGE_ME" && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException(
        "⚠️ JWT Key הוא ברירת מחדל! הגדר SUPERWAZE_JWT_KEY בפרודקשן לפני הפעלת השרת.");

builder.Services.AddAuthentication(o =>
{
    o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    o.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(o =>
{
    o.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    o.SaveToken = true;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer           = true,
        ValidateAudience         = true,
        ValidateLifetime         = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer              = issuer,
        ValidAudience            = audience,
        IssuerSigningKey         = signingKey,
        ClockSkew                = TimeSpan.FromSeconds(30)
    };
    // SignalR WebSocket לא שולח Authorization header — קוראים JWT מ-query string
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var accessToken = ctx.Request.Query["access_token"];
            var path = ctx.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) &&
                path.StartsWithSegments("/hubs"))
            {
                ctx.Token = accessToken;
            }
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();

// ══════════════════════════════════════════════════════════
//  6. Validation — FluentValidation auto-wire
// ══════════════════════════════════════════════════════════
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<PredictRequestValidator>();

// ══════════════════════════════════════════════════════════
//  7. Rate Limiting — הגנה מפני brute-force ו-DDoS
// ══════════════════════════════════════════════════════════
builder.Services.AddRateLimiter(opt =>
{
    opt.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Predict / Navigation: 20 req/min per IP
    opt.AddPolicy("predict_nav_20rpm", ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window      = TimeSpan.FromMinutes(1),
            QueueLimit  = 0
        });
    });
    // Auth: 5 req/min per IP — brute-force protection
    opt.AddPolicy("auth_5rpm", ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter("auth:" + ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window      = TimeSpan.FromMinutes(1),
            QueueLimit  = 0
        });
    });
});

// ══════════════════════════════════════════════════════════
//  8. CORS — רק origins מאושרים
// ══════════════════════════════════════════════════════════
var allowedOrigins = builder.Configuration.GetSection("App:AllowedOrigins").Get<string[]>()
    ?? Array.Empty<string>();

builder.Services.AddCors(opt => opt.AddPolicy("prod", p =>
    p.WithOrigins(allowedOrigins)
     .AllowAnyHeader()
     .WithMethods("GET", "POST", "PATCH", "DELETE")  // V19: frontend uses PATCH (status, quantity, profile) + DELETE (remove item)
     .AllowCredentials()));

// ══════════════════════════════════════════════════════════
//  9. Cache — Redis בפרודקשן, MemoryCache ב-dev
// ══════════════════════════════════════════════════════════
bool redisEnabled = builder.Configuration.GetValue<bool>("Redis:Enabled");
if (redisEnabled)
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = builder.Configuration["Redis:ConnectionString"];
        o.InstanceName  = "superwaze:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddMemoryCache(o => o.SizeLimit = 1000);

// ══════════════════════════════════════════════════════════
//  10. SignalR + Health Checks
// ══════════════════════════════════════════════════════════
builder.Services.AddSignalR();
builder.Services.AddHealthChecks()
    .AddNpgSql(postgresConn, name: "postgres");

// ══════════════════════════════════════════════════════════
//  11. QueueModel — אופציות + שירותים
// ══════════════════════════════════════════════════════════
builder.Services.AddOptions<QueueModelOptions>()
    .Bind(builder.Configuration.GetSection(QueueModelOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<QueueModelOptions>, QueueModelOptionsValidator>();

builder.Services.AddScoped<IQueueOutlierFilter, WeightedDoubleMadOutlierFilter>();
builder.Services.AddScoped<IQueueStateUpdater,  QueueStateUpdater>();
builder.Services.AddScoped<IQueuePredictor,     QueuePredictor>();

// ══════════════════════════════════════════════════════════
//  12. Application Services — שכבת הלוגיקה העסקית
// ══════════════════════════════════════════════════════════
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<BasketService>();
builder.Services.AddSingleton<PromoEngine>();  // stateless — singleton safe
builder.Services.AddScoped<IQueueService, QueueService>();
builder.Services.AddSingleton<TimeService>();
// AddHttpClient<T> כבר רושם את T ב-DI עם HttpClient מנוהל.
// אין צורך ב-AddScoped<T> נוסף — זה ידרוס את ההזרקה.
builder.Services.AddHttpClient<TrafficService>();
builder.Services.AddSingleton<RouteOptimizer>();
builder.Services.AddScoped<NavigationPlanService>();
builder.Services.AddScoped<RecommendationService>();
builder.Services.AddScoped<CheckoutLaneService>();
builder.Services.AddScoped<LaneClassifier>();
builder.Services.AddSingleton<GmmClusterer>();

// Compiles EF query plans for /predict & /products/search at boot (fire-and-forget,
// read-only) so the first real request doesn't pay the ~12s cold-start cost.
builder.Services.AddHostedService<StartupWarmupService>();

// ══════════════════════════════════════════════════════════
//  Middleware Pipeline — סדר חשוב!
// ══════════════════════════════════════════════════════════
var app = builder.Build();

// Apply pending EF Core migrations at startup.
// Per project convention: EF Migrate() is the single source of truth for schema changes.
// Note: if no EF migrations exist yet (fresh project), this is a no-op — the schema
// must already exist (e.g. from the SQL files in db/migrations/).
// To generate the initial EF migration after first DB setup:
//   dotnet ef migrations add InitialSchema --project backend/SuperWaze.Api
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    try { db.Database.Migrate(); }
    catch (Exception ex) { Log.Warning(ex, "DB Migrate() failed — check DB connectivity and migrations."); }
}

app.UseSerilogRequestLogging();
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseCors("prod");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");

// Swagger רק בפיתוח — לא חושפים API schema בפרודקשן
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapHub<StoreActivityHub>("/hubs/store-activity");

Log.Information("🚀 SuperWaze API started — env={Env}", app.Environment.EnvironmentName);
app.Run();

}
catch (Exception ex)
{
    Log.Fatal(ex, "💀 SuperWaze API crashed during startup");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
