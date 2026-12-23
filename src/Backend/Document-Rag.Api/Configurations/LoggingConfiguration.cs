using Serilog;
using Document_Rag.Api.Logging;
using Document_Rag.Services.Logging;

namespace Document_Rag.Api.Configurations;

public static class LoggingConfiguration
{
    public static WebApplicationBuilder AddSerilogLogging(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<LogBuffer>();

        builder.Host.UseSerilog((context, services, config) => config
            .ReadFrom.Configuration(context.Configuration)
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(builder.Environment.ContentRootPath, "logs", "log-.txt"),
                rollingInterval: RollingInterval.Day)
            .WriteTo.Sink(new LogBufferSink(services.GetRequiredService<LogBuffer>())));

        return builder;
    }
}
