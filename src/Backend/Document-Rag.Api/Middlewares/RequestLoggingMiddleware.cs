namespace Document_Rag.Api.Middlewares;

public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);
        logger.LogInformation("{Method} {Path} -> {StatusCode}",
            context.Request.Method, context.Request.Path, context.Response.StatusCode);
    }
}
