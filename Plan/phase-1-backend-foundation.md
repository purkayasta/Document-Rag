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
dotnet new classlib -n Document-Rag.Services -o src/Backend/Document-Rag.Services
dotnet new webapi -n Document-Rag.Api -o src/Backend/Document-Rag.Api --use-minimal-apis
dotnet new console -n Document-Rag.Migrator -o src/Backend/Document-Rag.Migrator
dotnet sln add src/Backend/Document-Rag.Services
dotnet sln add src/Backend/Document-Rag.Api
dotnet sln add src/Backend/Document-Rag.Migrator
dotnet add src/Backend/Document-Rag.Api reference src/Backend/Document-Rag.Services
```

Target `net10.0` in all three `.csproj` files.

**Rationale**: Services project holds all business logic. API is the HTTP layer. Migrator is a standalone console app that owns schema — no coupling to EF migration history.

### 1.2 — Add NuGet packages

**To Document-Rag.Services:**
```
Microsoft.EntityFrameworkCore.SqlServer          EF Core 10 + SQL Server provider (VECTOR support)
Microsoft.SemanticKernel                         SK core
Microsoft.SemanticKernel.Connectors.Ollama       Ollama chat + embedding connector
Microsoft.Extensions.DependencyInjection         DI for ServiceCollectionExtensions
```

`Microsoft.EntityFrameworkCore.Tools` and `Microsoft.EntityFrameworkCore.Design` are **not needed** — schema is managed by DbUp in the Migrator project, not by EF migrations.

**To Document-Rag.Api:**
```
(inherits everything via project reference to Services)
```

**To Document-Rag.Migrator:**
```
DbUp-SqlServer    DbUp core + SQL Server support
```

Install SK Ollama as prerelease:
```
dotnet add package Microsoft.SemanticKernel.Connectors.Ollama --prerelease --project src/Backend/Document-Rag.Services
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

  migrator:
    build:
      context: ./src/Backend
      dockerfile: Document-Rag.Migrator/Dockerfile
    depends_on:
      sqlserver:
        condition: service_healthy
    restart: on-failure
    environment:
      ConnectionStrings__DefaultConnection: "Server=sqlserver,1433;Database=Document-Rag;User Id=sa;Password=Document-Rag_Str0ng!;TrustServerCertificate=True"

  api:
    build:
      context: ./src/Backend
      dockerfile: Document-Rag.Api/Dockerfile
    ports:
      - "5000:8080"
    depends_on:
      sqlserver:
        condition: service_healthy
      migrator:
        condition: service_completed_successfully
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

Create `src/Backend/Document-Rag.Api/Dockerfile`. The build context is `./src/Backend`, so both Services and Api projects are available:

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

### 1.4a — Migrator project

The Migrator is a .NET console app that owns schema creation. DbUp runs scripts embedded as resources in alphabetical order, tracks which have run in a `SchemaVersions` table, and is idempotent — safe to re-run on every `docker-compose up`.

#### SQL scripts

Mark all `.sql` files as `EmbeddedResource` in `Document-Rag.Migrator.csproj`:
```xml
<ItemGroup>
  <EmbeddedResource Include="Scripts/**/*.sql" />
</ItemGroup>
```

**`src/Backend/Document-Rag.Migrator/Scripts/Tables/0001_InitialSchema.sql`**
```sql
CREATE TABLE Documents (
    Id              UNIQUEIDENTIFIER    NOT NULL,
    FileName        NVARCHAR(500)       NOT NULL,
    StoredPath      NVARCHAR(1000)      NOT NULL,
    ContentHash     NVARCHAR(64)        NOT NULL,
    MarkdownContent NVARCHAR(MAX)       NOT NULL,
    Tags            json                    NULL,
    TagsEmbedding   VECTOR(768)             NULL,
    CreatedAt       DATETIME2           NOT NULL DEFAULT GETUTCDATE(),
    CONSTRAINT PK_Documents PRIMARY KEY (Id)
);

CREATE TABLE DocumentChunks (
    Id          UNIQUEIDENTIFIER    NOT NULL,
    DocumentId  UNIQUEIDENTIFIER    NOT NULL,
    ChunkIndex  INT                 NOT NULL,
    Content     NVARCHAR(MAX)       NOT NULL,
    Embedding   VECTOR(768)         NOT NULL,
    CreatedAt   DATETIME2           NOT NULL DEFAULT GETUTCDATE(),
    CONSTRAINT PK_DocumentChunks PRIMARY KEY (Id),
    CONSTRAINT FK_DocumentChunks_Documents FOREIGN KEY (DocumentId)
        REFERENCES Documents (Id) ON DELETE CASCADE
);

CREATE TABLE Sessions (
    Id        UNIQUEIDENTIFIER    NOT NULL,
    Title     NVARCHAR(500)       NOT NULL DEFAULT 'New Conversation',
    CreatedAt DATETIME2           NOT NULL DEFAULT GETUTCDATE(),
    UpdatedAt DATETIME2           NOT NULL DEFAULT GETUTCDATE(),
    CONSTRAINT PK_Sessions PRIMARY KEY (Id)
);

CREATE TABLE Messages (
    Id        UNIQUEIDENTIFIER    NOT NULL,
    SessionId UNIQUEIDENTIFIER    NOT NULL,
    Role      NVARCHAR(20)        NOT NULL,
    Content   NVARCHAR(MAX)       NOT NULL,
    CreatedAt DATETIME2           NOT NULL DEFAULT GETUTCDATE(),
    CONSTRAINT PK_Messages PRIMARY KEY (Id),
    CONSTRAINT FK_Messages_Sessions FOREIGN KEY (SessionId)
        REFERENCES Sessions (Id) ON DELETE CASCADE
);
```

**`src/Backend/Document-Rag.Migrator/Scripts/Indexes/0002_Indexes.sql`**
```sql
CREATE UNIQUE INDEX UX_Documents_ContentHash ON Documents (ContentHash);
```

#### Program.cs

**`src/Backend/Document-Rag.Migrator/Program.cs`**

```csharp
using DbUp;
using System.Reflection;

var connectionString = args.Length > 0
    ? args[0]
    : Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
      ?? throw new InvalidOperationException("Connection string not provided.");

// Create the database if it does not exist
EnsureDatabase.For.SqlDatabase(connectionString);

var upgrader = DeployChanges.To
    .SqlDatabase(connectionString)
    .WithScriptsEmbeddedInAssembly(Assembly.GetExecutingAssembly())
    .WithTransactionPerScript()
    .LogToConsole()
    .Build();

var result = upgrader.PerformUpgrade();

if (!result.Successful)
{
    Console.Error.WriteLine(result.Error);
    return 1;
}

Console.WriteLine("Migration complete.");
return 0;
```

Scripts are discovered and run in alphabetical order by their embedded resource name (`Scripts/Indexes/...` before `Scripts/Tables/...` would be wrong — the `0001`/`0002` prefix plus `Tables` < `Indexes` alphabetically ensures correct order). DbUp records each executed script in `SchemaVersions` — re-running is a no-op for already-applied scripts.

#### Dockerfile

**`src/Backend/Document-Rag.Migrator/Dockerfile`**

```dockerfile
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS base

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Document-Rag.Migrator/Document-Rag.Migrator.csproj", "Document-Rag.Migrator/"]
RUN dotnet restore "Document-Rag.Migrator/Document-Rag.Migrator.csproj"
COPY . .
RUN dotnet publish "Document-Rag.Migrator/Document-Rag.Migrator.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Document-Rag.Migrator.dll"]
```

Uses `dotnet/runtime` (not `aspnet`) — this is a plain console app with no web server.

---

### 1.5 — Entity models (in Services project)

Create in `src/Backend/Document-Rag.Services/Models/`. All entities use `Guid.CreateVersion7()` as the default ID — sequential, time-ordered, better for SQL Server B-tree indexes than random v4 GUIDs.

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

Create `src/Backend/Document-Rag.Services/Infrastructure/AppDbContext.cs`:

```csharp
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // DbUp owns the schema — these calls tell EF the column types that already exist
        modelBuilder.Entity<Document>()
            .Property(d => d.Tags)
            .HasColumnType("json");

        modelBuilder.Entity<Document>()
            .Property(d => d.TagsEmbedding)
            .HasColumnType("vector(768)");

        modelBuilder.Entity<DocumentChunk>()
            .Property(c => c.Embedding)
            .HasColumnType("vector(768)");

        modelBuilder.Entity<Document>()
            .HasIndex(d => d.ContentHash)
            .IsUnique();

        modelBuilder.Entity<DocumentChunk>()
            .HasOne(c => c.Document)
            .WithMany(d => d.Chunks)
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Message>()
            .HasOne(m => m.Session)
            .WithMany(s => s.Messages)
            .HasForeignKey(m => m.SessionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
```

### 1.7 — Typed options (in Services project)

Create `src/Backend/Document-Rag.Services/Options/` with these files:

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

Create `src/Backend/Document-Rag.Api/appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Database=Document-Rag;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "Ollama": {
    "BaseUrl": "http://localhost:11434",
    "EmbeddingModel": "nomic-embed-text",
    "ChatModel": "phi4-mini"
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

Create `src/Backend/Document-Rag.Services/ServiceCollectionExtensions.cs`. This centralizes all DI registration so the API project stays thin:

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

        // UseCompatibilityLevel(170) is still required at runtime so EF can read/write
        // the native json and vector columns that DbUp created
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

Create `src/Backend/Document-Rag.Api/Program.cs`. It's now very thin — just setup + endpoint registration:

```csharp
using Document_Rag.Services;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 52_428_800); // 50 MB

builder.Services.AddApplicationServices(builder.Configuration);

builder.Services.AddCors(opt => opt.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();
app.UseCors();

app.MapHealthEndpoints();

app.Run();
```

No `MigrateAsync` call — schema is applied by the Migrator container before the API starts (enforced by `service_completed_successfully` in docker-compose). The API only needs a working database, not to manage schema itself.

### 1.11 — Health endpoint (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/HealthEndpoints.cs`. The `GET /health` checks DB connectivity and Ollama model availability:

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

### 1.12 — Schema migration

Schema is managed entirely by the Migrator project. No `dotnet ef migrations` commands are used.

To apply schema locally (outside Docker), run the Migrator directly:
```
dotnet run --project src/Backend/Document-Rag.Migrator -- "Server=localhost;Database=Document-Rag;Trusted_Connection=True;TrustServerCertificate=True"
```

In Docker, `docker-compose up` runs the migrator container first and the API waits for it to exit successfully before starting.

---

## Verify Phase 1 Complete

- [ ] Three projects created: `Document-Rag.Services`, `Document-Rag.Api`, `Document-Rag.Migrator`
- [ ] `Document-Rag.Api` has project reference to `Document-Rag.Services`
- [ ] Migrator has no reference to Services or Api — standalone console app
- [ ] SQL scripts are `EmbeddedResource` in Migrator csproj
- [ ] `docker-compose up` starts all three containers in order: sqlserver → migrator → api
- [ ] Migrator container exits 0 and `SchemaVersions` table exists in DB with 2 entries
- [ ] All 4 tables exist in the DB (verify via SSMS): Documents, DocumentChunks, Sessions, Messages
- [ ] `DocumentChunks.Embedding` column is `vector(768)` type
- [ ] `Documents.ContentHash` column has a unique index (`UX_Documents_ContentHash`)
- [ ] Both FK relationships have `ON DELETE CASCADE`
- [ ] Re-running `docker-compose up` is idempotent — migrator exits 0 without re-applying scripts
- [ ] `GET /health` returns 200 with `database: "ok"`, both models showing `"ok"`
- [ ] `AppDbContext` lives in `Services` project, not API
- [ ] API `Program.cs` has no migration logic — schema is the Migrator's responsibility
- [ ] Projects are under `src/Backend/`, docker-compose.yml is at repo root
