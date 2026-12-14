using Document_Rag.Services.Logging;
using Serilog;

namespace Document_Rag.Api.Configurations;

public static class LoggingConfiguration
{
    public static WebApplicationBuilder AddSerilogLogging(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<LogBroadcaster>();

        builder.Host.UseSerilog((context, services, config) => config
            .ReadFrom.Configuration(context.Configuration)
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(builder.Environment.ContentRootPath, "logs", "log-.txt"),
                rollingInterval: RollingInterval.Day)
            .WriteTo.Sink(new BroadcastLogSink(services.GetRequiredService<LogBroadcaster>())));

        return builder;
    }
}
