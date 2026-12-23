using System.Diagnostics;
using Document_Rag.Api.Logging;

namespace Document_Rag.Api.Middlewares;

/// <summary>
/// Logs one line per request. The line's category is the matched endpoint ("GET /documents/{id:long}"), so the
/// Logs page shows and filters by endpoint; requests that match no endpoint are logged under this class.
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILoggerFactory loggerFactory)
{
    private readonly ILogger _unmatchedLogger = loggerFactory.CreateLogger<RequestLoggingMiddleware>();

    public async Task InvokeAsync(HttpContext context)
    {
        var startedAt = Stopwatch.GetTimestamp();
        await next(context);

        // The factory caches loggers by category, so this is a lookup, not an allocation per request.
        var logger = GetEndpointCategory(context) is { } category ? loggerFactory.CreateLogger(category) : _unmatchedLogger;

        using (logger.BeginScope(new Dictionary<string, object> { [LogGroups.PropertyName] = GetLogGroup(context) }))
        {
            logger.LogInformation("{Method} {Path} -> {StatusCode} in {ElapsedMs:0} ms",
                context.Request.Method, context.Request.Path, context.Response.StatusCode,
                Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        }
    }

    /// <summary>"{METHOD} {route template}" of the matched endpoint, or null when no endpoint matched.</summary>
    private static string? GetEndpointCategory(HttpContext context)
    {
        if (context.GetEndpoint() is not RouteEndpoint { RoutePattern.RawText: { Length: > 0 } route })
            return null;

        return $"{context.Request.Method} {(route.StartsWith('/') ? route : "/" + route)}";
    }

    /// <summary>System for endpoints marked <see cref="SystemEndpointMetadata"/> and for background polls; otherwise Application.</summary>
    private static string GetLogGroup(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<SystemEndpointMetadata>() is not null
        || string.Equals(context.Request.Headers[LogGroups.PollHeader], "true", StringComparison.OrdinalIgnoreCase)
            ? LogGroups.System
            : LogGroups.Application;
}
