using System.Text.Json;
using Document_Rag.Services.Documents;
using Document_Rag.Services.Ingestion.Converters;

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
            var (status, message) = ex switch
            {
                DuplicateDocumentException => (StatusCodes.Status409Conflict, ex.Message),
                DocumentConversionException => (StatusCodes.Status422UnprocessableEntity, ex.Message),
                HttpRequestException => (StatusCodes.Status503ServiceUnavailable, "AI service is unavailable."),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.")
            };

            if (status >= StatusCodes.Status500InternalServerError)
                logger.LogError(ex, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
            else
                logger.LogWarning("{Method} {Path} rejected with {StatusCode}: {Reason}",
                    context.Request.Method, context.Request.Path, status, ex.Message);

            if (context.Response.HasStarted) return;

            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }), context.RequestAborted);
        }
    }
}
