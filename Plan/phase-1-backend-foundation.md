# Phase 1 — Backend Foundation

## Goal
A running .NET 10 minimal API project wired to SQL Server 2025 (via Docker Compose), EF Core 10, and Semantic Kernel with Ollama. All tables created via migration, health check endpoint confirms DB + Ollama connectivity.

---

## Prerequisites

Before starting, ensure the following are installed on the host:
- .NET 10 SDK
- Docker Desktop (for SQL Server 2025 container)
- Ollama installed and running on `localhost:11434`

Pull required Ollama models:
```
ollama pull nomic-embed-text
ollama pull phi4-mini
```

Both models together use ~2.8GB VRAM — comfortable within a 4GB GPU.

---

## Tasks

### 1.1 — Create solution and projects

```
dotnet new sln -n Document-Rag
dotnet new classlib -n Document-Rag.Services
dotnet new webapi -n Document-Rag.Api --use-minimal-apis
dotnet sln add backend/Document-Rag.Services
dotnet sln add backend/Document-Rag.Api
dotnet add backend/Document-Rag.Api reference backend/Document-Rag.Services
```

Target `net10.0` in both `.csproj` files.

**Rationale**: Services project holds all business logic and can be reused by API, CLI, or other interfaces. API project is just the HTTP layer.

### 1.2 — Add NuGet packages

**To Document-Rag.Services:**
```
Microsoft.EntityFrameworkCore.SqlServer          EF Core 10 + SQL Server provider (VECTOR support)
Microsoft.EntityFrameworkCore.Tools              dotnet-ef CLI
Microsoft.EntityFrameworkCore.Design             migration scaffolding
Microsoft.SemanticKernel                         SK core
Microsoft.SemanticKernel.Connectors.Ollama       Ollama chat + embedding connector
Microsoft.Extensions.DependencyInjection         DI for ServiceCollectionExtensions
```

**To Document-Rag.Api:**
```
(inherits everything via project reference to Services)
```

Install SK Ollama as prerelease:
```
dotnet add package Microsoft.SemanticKernel.Connectors.Ollama --prerelease --project backend/Document-Rag.Services
```

### 1.3 — Docker Compose

Create `docker-compose.yml` at the repo root:

```yaml
services:
  sqlserver:
    image: mcr.microsoft.com/mssql/server:2025-latest
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: "Document-Rag_Str0ng!"
    ports:
      - "1433:1433"
    volumes:
      - sqlserver_data:/var/opt/mssql
    healthcheck:
      test: ["CMD-SHELL", "/opt/mssql-tools/bin/sqlcmd -S localhost -U sa -P Document-Rag_Str0ng! -Q 'SELECT 1' || exit 1"]
      interval: 10s
      retries: 10
      start_period: 30s

  api:
    build:
      context: ./backend
      dockerfile: Document-Rag.Api/Dockerfile
    ports:
      - "5000:8080"
    depends_on:
      sqlserver:
        condition: service_healthy
    environment:
      ASPNETCORE_ENVIRONMENT: Development
      ConnectionStrings__DefaultConnection: "Server=sqlserver,1433;Database=Document-Rag;User Id=sa;Password=Document-Rag_Str0ng!;TrustServerCertificate=True"
      Ollama__BaseUrl: "http://host.docker.internal:11434"
      Ollama__EmbeddingModel: "nomic-embed-text"
      Ollama__ChatModel: "phi4-mini"
      FileStorage__UploadPath: "/app/uploads"

volumes:
  sqlserver_data:
```

### 1.4 — Dockerfile for the API

Create `backend/Document-Rag.Api/Dockerfile`. The build context is `./backend`, so both Services and Api projects are available:

```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
RUN mkdir -p /app/uploads

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Document-Rag.Services/Document-Rag.Services.csproj", "Document-Rag.Services/"]
COPY ["Document-Rag.Api/Document-Rag.Api.csproj", "Document-Rag.Api/"]
RUN dotnet restore "Document-Rag.Api/Document-Rag.Api.csproj"
COPY . .
RUN dotnet publish "Document-Rag.Api/Document-Rag.Api.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Document-Rag.Api.dll"]
```

### 1.5 — Entity models (in Services project)

Create in `backend/Document-Rag.Services/Models/`. All entities use `Guid.CreateVersion7()` as the default ID — sequential, time-ordered, better for SQL Server B-tree indexes than random v4 GUIDs.

**Document.cs**
```csharp
public class Document
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;  // SHA-256 hex
    public string MarkdownContent { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];           // JSON array — SQL Server native JSON
    public float[] TagsEmbedding { get; set; } = [];       // centroid of all tag embeddings → VECTOR(768)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<DocumentChunk> Chunks { get; set; } = [];
}
```

**DocumentChunk.cs**
```csharp
public class DocumentChunk
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DocumentId { get; set; }
    public Document Document { get; set; } = null!;
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public float[] Embedding { get; set; } = [];   // mapped to VECTOR(768)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
```

**Session.cs**
```csharp
public class Session
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Title { get; set; } = "New Conversation";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<Message> Messages { get; set; } = [];
}
```

**Message.cs**
```csharp
public class Message
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public string Role { get; set; } = string.Empty;    // "user" or "assistant"
    public string Content { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
```

### 1.6 — AppDbContext (in Services project)

Create `backend/Document-Rag.Services/Infrastructure/AppDbContext.cs`:

```csharp
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Tags stored as the native json type (SQL Server 2025)
        // With UseCompatibilityLevel(170), EF Core 10 automatically uses the
        // native json column type for primitive collections — no HasColumnType override needed.
        // The database engine validates JSON on write; invalid JSON is rejected at the DB level.
        modelBuilder.Entity<Document>()
            .Property(d => d.Tags)
            .HasColumnType("json");

        // TagsEmbedding — centroid of all tag embeddings, used for semantic pre-filtering
        modelBuilder.Entity<Document>()
            .Property(d => d.TagsEmbedding)
            .HasColumnType("vector(768)");

        // VECTOR(768) for chunk embeddings
        modelBuilder.Entity<DocumentChunk>()
            .Property(c => c.Embedding)
            .HasColumnType("vector(768)");

        // Unique index on ContentHash to enforce dedup
        modelBuilder.Entity<Document>()
            .HasIndex(d => d.ContentHash)
            .IsUnique();

        // Cascade delete: removing a Document removes its chunks
        modelBuilder.Entity<DocumentChunk>()
            .HasOne(c => c.Document)
            .WithMany(d => d.Chunks)
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        // Cascade delete: removing a Session removes its messages
        modelBuilder.Entity<Message>()
            .HasOne(m => m.Session)
            .WithMany(s => s.Messages)
            .HasForeignKey(m => m.SessionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
```

### 1.7 — Typed options (in Services project)

Create `backend/Document-Rag.Services/Options/` with these files:

```csharp
public class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    public string ChatModel { get; set; } = "phi4-mini";
}

public class FileStorageOptions
{
    public string UploadPath { get; set; } = "uploads";
}

public class RagOptions
{
    public int TopK { get; set; } = 5;
    public int ChunkSize { get; set; } = 2000;           // characters (~500 tokens)
    public int ChunkOverlap { get; set; } = 400;         // characters (~100 tokens)
    public float RelevanceThreshold { get; set; } = 0.5f;    // cosine distance cutoff; chunks above this are discarded
    public float TagMatchThreshold { get; set; } = 0.3f;     // tag distance cutoff; tags above this are ignored in pre-filter
}
```

### 1.8 — appsettings.json (in API project)

Create `backend/Document-Rag.Api/appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=Document-Rag;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "Ollama": {
    "BaseUrl": "http://localhost:11434",
    "EmbeddingModel": "nomic-embed-text",
    "ChatModel": "phi4-mini:3.8b"
  },
  "FileStorage": {
    "UploadPath": "uploads"
  },
  "Rag": {
    "TopK": 5,
    "ChunkSize": 2000,
    "ChunkOverlap": 400,
    "RelevanceThreshold": 0.5,
    "TagMatchThreshold": 0.3
  }
}
```

### 1.9 — ServiceCollectionExtensions (in Services project)

Create `backend/Document-Rag.Services/ServiceCollectionExtensions.cs`. This centralizes all DI registration so the API project stays thin:

```csharp
namespace Document_Rag.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.Ollama;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Options
        services.Configure<OllamaOptions>(configuration.GetSection("Ollama"));
        services.Configure<FileStorageOptions>(configuration.GetSection("FileStorage"));
        services.Configure<RagOptions>(configuration.GetSection("Rag"));

        // EF Core — UseCompatibilityLevel(170) for SQL Server 2025 native json/vector types
        services.AddDbContext<AppDbContext>(opt =>
            opt.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                sqlOpts => sqlOpts.UseCompatibilityLevel(170)));

        // Semantic Kernel — Ollama
        var ollamaOptions = configuration.GetSection("Ollama").Get<OllamaOptions>()!;
        services.AddSingleton<OllamaApiClient>(_ =>
            new OllamaApiClient(new Uri(ollamaOptions.BaseUrl)));

        services.AddSingleton<IChatCompletionService>(sp =>
            sp.GetRequiredService<OllamaApiClient>().AsChatCompletionService(ollamaOptions.ChatModel));

        services.AddSingleton<ITextEmbeddingGenerationService>(sp =>
            sp.GetRequiredService<OllamaApiClient>().AsTextEmbeddingGenerationService(ollamaOptions.EmbeddingModel));

        // Distributed cache — in-memory for now, swap to Redis by one line change
        services.AddDistributedMemoryCache();

        // Business services — add as needed in later phases
        // services.AddScoped<DocumentIngestionService>();
        // services.AddScoped<ChatService>();
        // etc.

        return services;
    }
}
```

### 1.10 — Program.cs (in API project)

Create `backend/Document-Rag.Api/Program.cs`. It's now very thin — just setup + endpoint registration:

```csharp
using Document_Rag.Services;
using Document_Rag.Services.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// All business logic DI is in one call
builder.Services.AddApplicationServices(builder.Configuration);

// CORS (local dev)
builder.Services.AddCors(opt => opt.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();
app.UseCors();

// Endpoints registered in Phase 1 (health only), more added in later phases
app.MapHealthEndpoints();

// Auto-migrate on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

app.Run();
```

### 1.11 — Health endpoint (in API project)

Create `backend/Document-Rag.Api/Endpoints/HealthEndpoints.cs`. The `GET /health` checks DB connectivity and Ollama model availability:

```csharp
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.Connectors.Ollama;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

namespace Document_Rag.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (
            AppDbContext db,
            OllamaApiClient ollama,
            IOptions<OllamaOptions> opts) =>
        {
            var dbOk = await db.Database.CanConnectAsync();

            var models = await ollama.ListLocalModelsAsync();
            var modelNames = models.Select(m => m.Name).ToList();
            var embeddingOk = modelNames.Any(n => n.Contains(opts.Value.EmbeddingModel));
            var chatOk = modelNames.Any(n => n.Contains(opts.Value.ChatModel));

            return Results.Ok(new
            {
                database = dbOk ? "ok" : "error",
                embeddingModel = embeddingOk ? "ok" : $"not found ({opts.Value.EmbeddingModel})",
                chatModel = chatOk ? "ok" : $"not found ({opts.Value.ChatModel})"
            });
        });
    }
}
```

### 1.12 — EF Core migration

Run migration from the Services project (since AppDbContext lives there):

```
dotnet ef migrations add InitialSchema --project backend/Document-Rag.Services
dotnet ef database update --project backend/Document-Rag.Services
```

**Or** apply automatically on API startup (see `Program.cs` above — migrations run before the app serves requests).

---

## Verify Phase 1 Complete

- [ ] Both projects created: `Document-Rag.Services` and `Document-Rag.Api`
- [ ] `Document-Rag.Api` has project reference to `Document-Rag.Services`
- [ ] `docker-compose up` starts both containers without errors
- [ ] SQL Server container is healthy (health check passes)
- [ ] `GET /health` returns 200 with `database: "ok"`, both models showing `"ok"`
- [ ] All 4 tables exist in the DB (verify via SSMS or `dotnet ef dbcontext info`)
- [ ] `DocumentChunks.Embedding` column is `vector(768)` type
- [ ] `Documents.ContentHash` column has a unique index
- [ ] Both FK relationships have `ON DELETE CASCADE`
- [ ] `AppDbContext` lives in `Services` project, not API
- [ ] `ServiceCollectionExtensions` centralizes all DI — can be reused by CLI or other interfaces
- [ ] API `Program.cs` is minimal (< 20 lines of logic) — just calls `AddApplicationServices`
