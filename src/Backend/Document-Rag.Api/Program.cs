using Document_Rag.Api.Configurations;

var builder = WebApplication.CreateBuilder(args);

builder.AddSerilogLogging();
builder.AddApiServices();

var app = builder.Build();

await app.MigrateDatabaseAsync();

app.UseApiPipeline();
app.MapApiEndpoints();

await app.RunAsync();
