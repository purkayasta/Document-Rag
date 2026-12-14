using Document_Rag.Api.Middlewares;

namespace Document_Rag.Api.Configurations;

public static class PipelineConfiguration
{
    public static WebApplication UseApiPipeline(this WebApplication app)
    {
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseMiddleware<RequestLoggingMiddleware>();
        app.UseCors();
        return app;
    }
}
