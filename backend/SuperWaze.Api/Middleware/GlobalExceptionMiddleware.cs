using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace SuperWaze.Api.Middleware;

public sealed class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    public GlobalExceptionMiddleware(RequestDelegate next) => _next = next;

    public async Task Invoke(HttpContext ctx)
    {
        try { await _next(ctx); }
        catch (OperationCanceledException)
        {
            // Client disconnected — not a server error, skip logging
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unhandled exception");
            await WriteProblem(ctx, ex);
        }
    }

    private static async Task WriteProblem(HttpContext ctx, Exception ex)
    {
        ctx.Response.ContentType = "application/problem+json";
        int status = ex switch
        {
            DomainNotFoundException => 404,
            DomainValidationException => 400,
            UnauthorizedAccessException => 401,
            _ => 500
        };
        ctx.Response.StatusCode = status;
        var problem = new ProblemDetails
        {
            Status = status,
            Title = status switch { 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", _ => "Internal Server Error" },
            Detail = status == 500 ? "Unexpected server error." : ex.Message,
            Instance = ctx.Request.Path
        };
        await ctx.Response.WriteAsJsonAsync(problem);
    }
}

public sealed class DomainNotFoundException : Exception { public DomainNotFoundException(string m) : base(m) { } }
public sealed class DomainValidationException : Exception { public DomainValidationException(string m) : base(m) { } }
