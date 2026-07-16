using Document_Rag.Api.Endpoints;

namespace Document_Rag.Api.Configurations;

public static class EndpointConfiguration
{
    public static WebApplication MapApiEndpoints(this WebApplication app)
    {
        app.MapHealthEndpoints();
        app.MapDocumentEndpoints();
        app.MapSessionEndpoints();
        app.MapLogEndpoints();
        return app;
    }
}
