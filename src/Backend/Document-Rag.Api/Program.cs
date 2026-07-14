using Document_Rag.Services;
using Document_Rag.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 15_728_640); // 15 MB

builder.Services.AddApplicationServices(builder.Configuration);

builder.Services.AddCors(opt => opt.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();
app.UseCors();

app.MapHealthEndpoints();
app.MapDocumentEndpoints();
app.MapSessionEndpoints();

await app.RunAsync();
