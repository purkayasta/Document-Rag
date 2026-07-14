using Document_Rag.Services;
using Document_Rag.Api.Endpoints;
using Document_Rag.Services.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 15_728_640); // 15 MB

builder.Services.AddApplicationServices(builder.Configuration);

builder.Services.AddSingleton<LogBroadcaster>();

builder.Logging.ClearProviders();
builder.Logging.AddOpenTelemetry(otel =>
{
    otel.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("document-rag-api"));
    otel.IncludeFormattedMessage = true;
    otel.IncludeScopes = true;

    otel.AddConsoleExporter();   // dev-time visibility

    otel.AddOtlpExporter(o =>
    {
        o.Endpoint = new Uri(builder.Configuration["Otel:OtlpEndpoint"] ?? "http://localhost:4318");
        o.Protocol = OpenTelemetry.Exporter.OtlpExportProtocol.HttpProtobuf;
    });

    // Feeds the in-app SSE log page — a second, independent consumer of the same pipeline.
    otel.AddProcessor(sp => new BroadcastLogProcessor(sp.GetRequiredService<LogBroadcaster>()));
});

builder.Services.AddCors(opt => opt.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();
app.UseCors();

// One summary line per HTTP request (no built-in OTel equivalent of UseSerilogRequestLogging).
app.Use(async (ctx, next) =>
{
    var logger = ctx.RequestServices.GetRequiredService<ILogger<Program>>();
    await next();
    logger.LogInformation("{Method} {Path} -> {StatusCode}", ctx.Request.Method, ctx.Request.Path, ctx.Response.StatusCode);
});

app.MapHealthEndpoints();
app.MapDocumentEndpoints();
app.MapSessionEndpoints();
app.MapLogEndpoints();

await app.RunAsync();
