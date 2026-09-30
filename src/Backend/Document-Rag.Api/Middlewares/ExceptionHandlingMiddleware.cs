using System.Text.Json;
using Document_Rag.Services.Services.Exceptions;

namespace Document_Rag.Api.Middlewares;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted) return;

            var (status, message) = ex switch
            {
                DuplicateDocumentException => (StatusCodes.Status409Conflict, ex.Message),
                DocumentConversionException => (StatusCodes.Status422UnprocessableEntity, ex.Message),
                HttpRequestException => (StatusCodes.Status503ServiceUnavailable, "AI service (Ollama) is unavailable."),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.")
            };

            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }));
        }
    }
}
