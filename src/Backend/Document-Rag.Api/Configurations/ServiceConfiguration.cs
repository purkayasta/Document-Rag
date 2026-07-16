using Document_Rag.Services;

namespace Document_Rag.Api.Configurations;

public static class ServiceConfiguration
{
    public static WebApplicationBuilder AddApiServices(this WebApplicationBuilder builder)
    {
        const int maxUploadBytes = 15_728_640;
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = maxUploadBytes);

        builder.Services.AddApplicationServices(builder.Configuration);

        builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
            policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

        return builder;
    }
}
