# Phase 1 — Backend Foundation

## Goal
A running .NET 10 minimal API project wired to PostgreSQL + pgvector (via Docker Compose), EF Core 10, and Microsoft.Extensions.AI + Microsoft Agent Framework with Ollama (via Microsoft.Extensions.AI.Ollama). All tables created via migration, health check endpoint confirms DB + Ollama connectivity.

---

## Prerequisites

Before starting, ensure the following are installed on the host:
- .NET 10 SDK
- Docker Desktop (for the Postgres + pgvector container)
- Ollama installed and running on `localhost:11434`

Pull required Ollama models:
```
ollama pull nomic-embed-text
ollama pull phi4-mini
```

Both models together use ~2.8GB VRAM — comfortable within a 4GB GPU.

---

## Sub-phases

Build in this order — each sub-phase depends on the previous and ends at a checkpoint you can verify before moving on.

| Sub-phase | Delivers | Depends on |
|---|---|---|
| **1.1 Solution scaffolding & packages** | 3 projects, references, NuGet | Prerequisites |
| **1.2 Database schema & migrator** | DbUp console app, SQL scripts, `SchemaVersions` | 1.1 |
| **1.3 Domain & data layer** | Entity models, `AppDbContext`, options | 1.1 (mirrors 1.2 schema) |
| **1.4 Configuration & composition** | `appsettings.json`, DI registration | 1.3 |
| **1.5 API host & health check** | `Program.cs`, `GET /health` | 1.4 |
| **1.6 Containerization & run** | Dockerfiles, `docker-compose.yml`, full stack up | 1.2–1.5 |

---

## Sub-phase 1.1 — Solution scaffolding & packages

> **Delivers:** the three projects, their references, and all NuGet packages. · **Depends on:** prerequisites installed. · **Checkpoint:** `dotnet build` succeeds on an empty solution.

### 1.1.1 — Create solution and projects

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

### 1.1.2 — Add NuGet packages

**To Document-Rag.Services:**
```
Npgsql.EntityFrameworkCore.PostgreSQL             EF Core 10 + PostgreSQL provider
Pgvector                                           .NET vector type (Pgvector.Vector)
Pgvector.EntityFrameworkCore                       Maps Vector to the pgvector `vector` column type; .CosineDistance() LINQ translation
Microsoft.Extensions.AI                           IChatClient + IEmbeddingGenerator abstractions + DI helpers
Microsoft.Agents.AI                                Microsoft Agent Framework — ChatClientAgent, AgentThread (built on Microsoft.Extensions.AI)
Microsoft.Extensions.AI.Ollama                     First-party Ollama connector (prerelease) — OllamaChatClient (IChatClient) + OllamaEmbeddingGenerator (IEmbeddingGenerator)
Microsoft.Extensions.DependencyInjection          DI for ServiceCollectionExtensions
```

`Microsoft.EntityFrameworkCore.Tools` and `Microsoft.EntityFrameworkCore.Design` are **not needed** — schema is managed by DbUp in the Migrator project, not by EF migrations.

**To Document-Rag.Api:**
```
(inherits everything via project reference to Services)
```

**To Document-Rag.Migrator:**
```
DbUp-PostgreSQL    DbUp core + PostgreSQL support
```

Install the Ollama client, MEAI abstractions, and MAF:
```
dotnet add package Microsoft.Extensions.AI.Ollama --prerelease --project src/Backend/Document-Rag.Services
dotnet add package Microsoft.Extensions.AI --project src/Backend/Document-Rag.Services
dotnet add package Microsoft.Agents.AI --project src/Backend/Document-Rag.Services
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL --project src/Backend/Document-Rag.Services
dotnet add package Pgvector.EntityFrameworkCore --project src/Backend/Document-Rag.Services
```

No Semantic Kernel packages are needed — this project uses none of SK's orchestration (Kernel, plugins, planners). `Microsoft.Extensions.AI.Ollama`'s `OllamaChatClient` implements `IChatClient` and `OllamaEmbeddingGenerator` implements `IEmbeddingGenerator<string, Embedding<float>>` directly, and MAF's `ChatClientAgent` wraps that same `IChatClient` — no separate model client is needed for the agent layer.

> **MAF is a preview-stage package** — pin the exact version installed and confirm the extension method names (`CreateAIAgent`, `AgentThread` shape) against it; the samples in this plan reflect the framework's documented shape at time of writing, but preview APIs can shift between releases.

---

## Sub-phase 1.2 — Database schema & migrator

> **Delivers:** the DbUp console app that owns the schema, embedded SQL scripts, and the ability to apply them. · **Depends on:** 1.1. · **Checkpoint:** running the migrator against a local Postgres creates the `vector` extension, all 4 tables + `SchemaVersions`, and is idempotent on re-run.

The Migrator is a .NET console app that owns schema creation. DbUp runs scripts embedded as resources in alphabetical order, tracks which have run in a `SchemaVersions` table, and is idempotent — safe to re-run on every `docker-compose up`.

### 1.2.1 — SQL scripts

Mark all `.sql` files as `EmbeddedResource` in `Document-Rag.Migrator.csproj`:
```xml
<ItemGroup>
  <EmbeddedResource Include="Scripts/**/*.sql" />
</ItemGroup>
```

All objects live in a dedicated schema (**`rag`**), never Postgres's default `public`. The schema name is the single source of truth on both sides — DbUp creates and qualifies `rag.*` here, and EF's base configuration passes the same `"rag"` into every `ToTable(name, schema)` (see 1.3.2). Tables are **singular** (`Document`, not `Documents`); the plural stays only on the C# `DbSet<>` properties.

Every table carries the three `BaseEntity` columns — `Id`, `CreatedAt`, `UpdatedAt`. `Id` is a Postgres identity column (`BIGINT GENERATED ALWAYS AS IDENTITY`) — the database assigns it, never the app. The timestamps default to `now()` as a DB-side safety net; the app sets them explicitly on save (1.3.3). The `Role` column uses a native Postgres enum type (`rag.message_role`), not a string.

**`src/Backend/Document-Rag.Migrator/Scripts/01_Tables/0000_Extensions.sql`**
```sql
CREATE EXTENSION IF NOT EXISTS vector;   -- installed in public; the vector type is usable unqualified
CREATE SCHEMA IF NOT EXISTS rag;

-- Native enum type for Message.Role. DO block keeps the script idempotent (CREATE TYPE has no IF NOT EXISTS).
DO $$ BEGIN
    CREATE TYPE rag.message_role AS ENUM ('user', 'assistant');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;
```

**`src/Backend/Document-Rag.Migrator/Scripts/01_Tables/0001_InitialSchema.sql`**
```sql
CREATE TABLE rag.Document (
    Id              BIGINT          GENERATED ALWAYS AS IDENTITY,
    FileName        VARCHAR(500)    NOT NULL,
    StoredPath      VARCHAR(1000)   NOT NULL,
    ContentHash     VARCHAR(64)     NOT NULL,
    MarkdownContent TEXT            NOT NULL,
    Tags            jsonb               NULL,
    TagsEmbedding   vector(768)         NULL,
    CreatedAt       TIMESTAMPTZ     NOT NULL DEFAULT now(),
    UpdatedAt       TIMESTAMPTZ     NOT NULL DEFAULT now(),
    CONSTRAINT PK_Document PRIMARY KEY (Id)
);

CREATE TABLE rag.DocumentChunk (
    Id          BIGINT          GENERATED ALWAYS AS IDENTITY,
    DocumentId  BIGINT          NOT NULL,
    ChunkIndex  INT             NOT NULL,
    Content     TEXT            NOT NULL,
    Embedding   vector(768)     NOT NULL,
    CreatedAt   TIMESTAMPTZ     NOT NULL DEFAULT now(),
    UpdatedAt   TIMESTAMPTZ     NOT NULL DEFAULT now(),
    CONSTRAINT PK_DocumentChunk PRIMARY KEY (Id),
    CONSTRAINT FK_DocumentChunk_Document FOREIGN KEY (DocumentId)
        REFERENCES rag.Document (Id) ON DELETE CASCADE
);

CREATE TABLE rag.Session (
    Id                BIGINT          GENERATED ALWAYS AS IDENTITY,
    Title             VARCHAR(500)    NOT NULL DEFAULT 'New Conversation',
    AgentThreadState  jsonb               NULL,
    CreatedAt         TIMESTAMPTZ     NOT NULL DEFAULT now(),
    UpdatedAt         TIMESTAMPTZ     NOT NULL DEFAULT now(),
    CONSTRAINT PK_Session PRIMARY KEY (Id)
);

CREATE TABLE rag.Message (
    Id        BIGINT              GENERATED ALWAYS AS IDENTITY,
    SessionId BIGINT              NOT NULL,
    Role      rag.message_role    NOT NULL,
    Content   TEXT                NOT NULL,
    CreatedAt TIMESTAMPTZ         NOT NULL DEFAULT now(),
    UpdatedAt TIMESTAMPTZ         NOT NULL DEFAULT now(),
    CONSTRAINT PK_Message PRIMARY KEY (Id),
    CONSTRAINT FK_Message_Session FOREIGN KEY (SessionId)
        REFERENCES rag.Session (Id) ON DELETE CASCADE
);
```

**`src/Backend/Document-Rag.Migrator/Scripts/02_Indexes/0002_Indexes.sql`**
```sql
CREATE UNIQUE INDEX UX_Document_ContentHash ON rag.Document (ContentHash);

-- HNSW: approximate nearest-neighbour index, available immediately (no training step like IVFFlat)
CREATE INDEX IX_DocumentChunk_Embedding ON rag.DocumentChunk
    USING hnsw (Embedding vector_cosine_ops);

CREATE INDEX IX_Document_TagsEmbedding ON rag.Document
    USING hnsw (TagsEmbedding vector_cosine_ops);
```

### 1.2.2 — Migrator Program.cs

**`src/Backend/Document-Rag.Migrator/Program.cs`**

```csharp
using DbUp;
using System.Reflection;

var connectionString = args.Length > 0
    ? args[0]
    : Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
      ?? throw new InvalidOperationException("Connection string not provided.");

// Create the database if it does not exist
EnsureDatabase.For.PostgresqlDatabase(connectionString);

var upgrader = DeployChanges.To
    .PostgresqlDatabase(connectionString)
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

Scripts are discovered and run in alphabetical order by their embedded resource name. The `01_`/`02_` folder prefixes guarantee `01_Tables` always sorts before `02_Indexes` — relying on `Tables` vs `Indexes` sorting alphabetically on their own would be fragile (`I` < `T`, so a plain `Indexes`/`Tables` split would run index creation before the tables/columns they index exist). Within `01_Tables`, `0000_Extensions.sql` runs before `0001_InitialSchema.sql` so the `vector` type exists before it's used in a column definition. DbUp records each executed script in `SchemaVersions` — re-running is a no-op for already-applied scripts.

### 1.2.3 — Migrator Dockerfile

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

### 1.2.4 — Running the migrator

Schema is managed entirely by the Migrator project. No `dotnet ef migrations` commands are used.

To apply schema locally (outside Docker), run the Migrator directly:
```
dotnet run --project src/Backend/Document-Rag.Migrator -- "Host=localhost;Database=document_rag;Username=postgres;Password=postgres"
```

In Docker (sub-phase 1.6), `docker-compose up` runs the migrator container first and the API waits for it to exit successfully before starting.

---

## Sub-phase 1.3 — Domain & data layer

> **Delivers:** the entity models, `AppDbContext`, and typed options — the C# side of the schema created in 1.2. · **Depends on:** 1.1; column types mirror the SQL in 1.2. · **Checkpoint:** Services project compiles with the models + context.

### 1.3.1 — Entity models (in Services project)

Create in `src/Backend/Document-Rag.Services/Models/`. Every entity derives from a shared `BaseEntity` that owns the three columns common to all tables — `Id`, `CreatedAt`, `UpdatedAt`. None of them are ever set by hand in business code: `Id` is an **incremental identity** generated entirely by Postgres (`BIGINT GENERATED ALWAYS AS IDENTITY`) — the app never assigns it — and the two timestamps are stamped automatically on save by the `AppDbContext` (1.3.3). Entities themselves stay focused on their own fields.

Vector columns use `Pgvector.Vector` (namespace `Pgvector`, from the `Pgvector` package). This is `Pgvector.EntityFrameworkCore`'s mapping type for the pgvector `vector` column; a plain `float[]` does **not** map to a `vector` column.

**BaseEntity.cs**
```csharp
public abstract class BaseEntity
{
    public long Id { get; set; }             // DB-generated identity (bigint) — never set in code
    public DateTime CreatedAt { get; set; }  // set once, on insert (1.3.3)
    public DateTime UpdatedAt { get; set; }  // set on insert and every update (1.3.3)
}
```

**MessageRole.cs** — the `Role` column is a real Postgres enum type (`rag.message_role`), not a string. Npgsql's default snake-case translator maps `MessageRole.User` → `'user'` and `MessageRole.Assistant` → `'assistant'`.
```csharp
public enum MessageRole
{
    User,
    Assistant
}
```

**Document.cs**
```csharp
public class Document : BaseEntity
{
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;  // SHA-256 hex
    public string MarkdownContent { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];                // JSON array — Postgres native jsonb
    public Vector? TagsEmbedding { get; set; }                  // centroid of all tag embeddings → vector(768); null until tags generated
    public ICollection<DocumentChunk> Chunks { get; set; } = [];
}
```

**DocumentChunk.cs**
```csharp
public class DocumentChunk : BaseEntity
{
    public long DocumentId { get; set; }
    public Document Document { get; set; } = null!;
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public Vector Embedding { get; set; } = null!;   // mapped to vector(768)
}
```

**Session.cs**
```csharp
public class Session : BaseEntity
{
    public string Title { get; set; } = "New Conversation";
    public string? AgentThreadState { get; set; }               // serialized MAF AgentThread (jsonb) — see Phase 3
    public ICollection<Message> Messages { get; set; } = [];
}
```

**Message.cs**
```csharp
public class Message : BaseEntity
{
    public long SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public MessageRole Role { get; set; }                // Postgres enum rag.message_role
    public string Content { get; set; } = string.Empty;
}
```

### 1.3.2 — EF Core configurations (in Services project)

Two things every table shares — the singular `ToTable(name, schema)` mapping and the three `BaseEntity` columns — live in one abstract base configuration, so no per-entity config repeats them. The base takes the **schema name** as a constructor argument (never hardcodes `public`); each derived config supplies only its singular table name and its own columns/relationships.

Create in `src/Backend/Document-Rag.Services/Infrastructure/Configurations/`.

**BaseEntityConfiguration.cs**
```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Infrastructure.Configurations;

public abstract class BaseEntityConfiguration<TEntity>(string schema)
    : IEntityTypeConfiguration<TEntity> where TEntity : BaseEntity
{
    protected abstract string TableName { get; }   // singular, e.g. "Document"

    public void Configure(EntityTypeBuilder<TEntity> builder)
    {
        builder.ToTable(TableName, schema);                          // schema comes from the base — never "public"
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedOnAdd();           // Postgres identity — DB assigns it, EF reads it back
        builder.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
        ConfigureEntity(builder);
    }

    protected abstract void ConfigureEntity(EntityTypeBuilder<TEntity> builder);
}
```

**DocumentConfiguration.cs**
```csharp
public sealed class DocumentConfiguration(string schema) : BaseEntityConfiguration<Document>(schema)
{
    protected override string TableName => "Document";

    protected override void ConfigureEntity(EntityTypeBuilder<Document> builder)
    {
        builder.Property(d => d.Tags).HasColumnType("jsonb");
        builder.Property(d => d.TagsEmbedding).HasColumnType("vector(768)");
        builder.HasIndex(d => d.ContentHash).IsUnique();
        builder.HasMany(d => d.Chunks)
            .WithOne(c => c.Document)
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
```

**DocumentChunkConfiguration.cs**
```csharp
public sealed class DocumentChunkConfiguration(string schema) : BaseEntityConfiguration<DocumentChunk>(schema)
{
    protected override string TableName => "DocumentChunk";

    protected override void ConfigureEntity(EntityTypeBuilder<DocumentChunk> builder) =>
        builder.Property(c => c.Embedding).HasColumnType("vector(768)");
}
```

**SessionConfiguration.cs**
```csharp
public sealed class SessionConfiguration(string schema) : BaseEntityConfiguration<Session>(schema)
{
    protected override string TableName => "Session";

    protected override void ConfigureEntity(EntityTypeBuilder<Session> builder)
    {
        builder.Property(s => s.AgentThreadState).HasColumnType("jsonb");
        builder.HasMany(s => s.Messages)
            .WithOne(m => m.Session)
            .HasForeignKey(m => m.SessionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
```

**MessageConfiguration.cs**
```csharp
public sealed class MessageConfiguration(string schema) : BaseEntityConfiguration<Message>(schema)
{
    protected override string TableName => "Message";

    protected override void ConfigureEntity(EntityTypeBuilder<Message> builder) =>
        builder.Property(m => m.Role).HasColumnType("rag.message_role");  // maps to the Postgres enum type
}
```

### 1.3.3 — AppDbContext (in Services project)

Create `src/Backend/Document-Rag.Services/Infrastructure/AppDbContext.cs`. It owns the single schema constant (fed to every configuration), applies the configs, and stamps the `BaseEntity` timestamps on every save — `CreatedAt` once on insert, `UpdatedAt` on insert **and** every update — so business code never touches them:

```csharp
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public const string Schema = "rag";   // single source of truth; mirrors the DbUp scripts (1.2.1)

    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // DbUp owns the schema; HasPostgresExtension just declares the extension in EF's model (no-op here).
        modelBuilder.HasPostgresExtension("vector");

        // Declare the Postgres enum type (created by DbUp) so EF knows about it.
        // Runtime serialization is wired on the data source with MapEnum (see 1.4.2).
        modelBuilder.HasPostgresEnum<MessageRole>(Schema, "message_role");

        modelBuilder.ApplyConfiguration(new DocumentConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new DocumentChunkConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new SessionConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new MessageConfiguration(Schema));
    }

    public override int SaveChanges()
    {
        StampTimestamps();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void StampTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
                entry.Property(e => e.CreatedAt).IsModified = false;   // preserve the original insert time
            }
        }
    }
}
```

Because `UpdatedAt` is stamped here whenever an entity is `Modified`, the manual `session.UpdatedAt = DateTime.UtcNow` assignments in Phases 3–4 become redundant for any session that is itself modified in the same unit of work. Where a session must be bumped purely because a *child* `Message` was added (no scalar change on the session row), still touch the session so it enters the `Modified` state — the stamp only fires on tracked state changes.

### 1.3.4 — Typed options (in Services project)

Create `src/Backend/Document-Rag.Services/Options/` with these files:

```csharp
public class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    public string ChatModel { get; set; } = "phi4-mini";
    public int NumCtx { get; set; } = 8192;   // Ollama context window per chat call — see KT/context-window.html
}

public class FileStorageOptions
{
    public string UploadPath { get; set; } = "uploads";
}

public class RagOptions
{
    public int TopK { get; set; } = 5;
    public int MinChunkChars { get; set; } = 300;            // candidate chunks below this are merged into a neighbor
    public int MaxChunkChars { get; set; } = 2500;           // hard ceiling — force-split at nearest sentence boundary above this
    public double BreakpointPercentile { get; set; } = 0.95; // sentence-distance percentile that marks a topic-shift breakpoint
    public float RelevanceThreshold { get; set; } = 0.5f;    // cosine distance cutoff; chunks above this are discarded
    public float TagMatchThreshold { get; set; } = 0.3f;     // tag distance cutoff; tags above this are ignored in pre-filter
    public int MaxHistoryTokens { get; set; } = 3500;        // conversation-history budget; trimmed newest-first (see KT/context-window.html)
    public int ReservedAnswerTokens { get; set; } = 1024;    // window space reserved for the model's answer (num_predict / MaxOutputTokens)
}
```

---

## Sub-phase 1.4 — Configuration & composition

> **Delivers:** `appsettings.json` and the single DI entry point (`AddApplicationServices`) wiring DB context, Ollama clients, MAF agent, and cache. · **Depends on:** 1.3. · **Checkpoint:** Services + API compile; DI graph resolves at startup.

### 1.4.1 — appsettings.json (in API project)

Create `src/Backend/Document-Rag.Api/appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Database=document_rag;Username=postgres;Password=postgres"
  },
  "Ollama": {
    "BaseUrl": "http://localhost:11434",
    "EmbeddingModel": "nomic-embed-text",
    "ChatModel": "phi4-mini",
    "NumCtx": 8192
  },
  "FileStorage": {
    "UploadPath": "uploads"
  },
  "Rag": {
    "TopK": 5,
    "MinChunkChars": 300,
    "MaxChunkChars": 2500,
    "BreakpointPercentile": 0.95,
    "RelevanceThreshold": 0.5,
    "TagMatchThreshold": 0.3,
    "MaxHistoryTokens": 3500,
    "ReservedAnswerTokens": 1024
  }
}
```

### 1.4.2 — ServiceCollectionExtensions (in Services project)

Create `src/Backend/Document-Rag.Services/ServiceCollectionExtensions.cs`. This centralizes all DI registration so the API project stays thin:

```csharp
namespace Document_Rag.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Agents.AI;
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

        // Build an Npgsql data source that maps both the pgvector type and the rag.message_role
        // enum. Enum mapping must be registered on the data source (ADO layer), not just in the
        // EF model — HasPostgresEnum (1.3.3) tells EF; MapEnum tells the driver how to (de)serialize it.
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(
            configuration.GetConnectionString("DefaultConnection"));
        dataSourceBuilder.UseVector();                              // Pgvector.Npgsql — ADO-level vector support
        dataSourceBuilder.MapEnum<MessageRole>("rag.message_role"); // default snake_case translator → 'user'/'assistant'
        var dataSource = dataSourceBuilder.Build();

        services.AddDbContext<AppDbContext>(opt =>
            opt.UseNpgsql(dataSource, npgsqlOpts => npgsqlOpts.UseVector()));   // EF-level vector column mapping

        // Ollama via Microsoft.Extensions.AI.Ollama — OllamaChatClient implements IChatClient
        // and OllamaEmbeddingGenerator implements IEmbeddingGenerator<string, Embedding<float>>
        // natively. First-party, prerelease. No Semantic Kernel.
        var ollamaOptions = configuration.GetSection("Ollama").Get<OllamaOptions>()!;
        var ollamaUri = new Uri(ollamaOptions.BaseUrl);

        // Plain HttpClient for the health check (GET /api/tags — see HealthEndpoints).
        services.AddHttpClient();

        var chatClient = new OllamaChatClient(ollamaUri, modelId: ollamaOptions.ChatModel);

        services.AddChatClient(chatClient);

        services.AddEmbeddingGenerator(
            new OllamaEmbeddingGenerator(ollamaUri, modelId: ollamaOptions.EmbeddingModel));

        // Microsoft Agent Framework — wraps the same chat client. Static, hard-anti-hallucination
        // rules live in `instructions` (never change per-turn); per-turn RAG context is passed
        // alongside the user message at RunStreamingAsync time (Phase 3).
        services.AddSingleton<AIAgent>(_ => chatClient.CreateAIAgent(
            instructions: PromptBuilder.StaticInstructions));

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

> **Verify method/type names against the installed packages.** `AddChatClient` / `AddEmbeddingGenerator` are the Microsoft.Extensions.AI DI helpers; `OllamaChatClient` / `OllamaEmbeddingGenerator` are `Microsoft.Extensions.AI.Ollama`'s types (prerelease — confirm the `(Uri, modelId:)` constructor signature against the installed version). `UseVector()` is `Pgvector.EntityFrameworkCore`'s Npgsql option-builder extension. `CreateAIAgent` / `AIAgent` are Microsoft Agent Framework's entry points (`Microsoft.Agents.AI`) — confirm the exact signature against the installed preview version. Confirm `AddEmbeddingGenerator` resolves `IEmbeddingGenerator<string, Embedding<float>>` (float, not double). No `SKEXP0070` suppression is needed — Semantic Kernel is not referenced.

---

## Sub-phase 1.5 — API host & health check

> **Delivers:** the thin `Program.cs` host and `GET /health`. · **Depends on:** 1.4. · **Checkpoint:** API starts and `GET /health` returns 200.

### 1.5.1 — Program.cs (in API project)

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

### 1.5.2 — Health endpoint (in API project)

Create `src/Backend/Document-Rag.Api/Endpoints/HealthEndpoints.cs`. The `GET /health` checks DB connectivity and Ollama model availability:

```csharp
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;

namespace Document_Rag.Api.Endpoints;

public static class HealthEndpoints
{
    // Ollama's /api/tags returns {"models":[{"name":"..."}]}
    private record OllamaTags(List<OllamaModel> Models);
    private record OllamaModel(string Name);

    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", async (
            AppDbContext db,
            IHttpClientFactory httpFactory,
            IOptions<OllamaOptions> opts) =>
        {
            var dbOk = await db.Database.CanConnectAsync();

            var http = httpFactory.CreateClient();
            var tags = await http.GetFromJsonAsync<OllamaTags>($"{opts.Value.BaseUrl}/api/tags");
            var modelNames = tags?.Models.Select(m => m.Name).ToList() ?? [];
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
> `GetFromJsonAsync` uses case-insensitive web defaults, so `Models`/`Name` map to Ollama's lowercase `models`/`name`. A failed connection throws — wrap in try/catch if you want `/health` to report Ollama down as `"error"` rather than 500.

---

## Sub-phase 1.6 — Containerization & run

> **Delivers:** the API Dockerfile, `docker-compose.yml`, and the full stack running together. · **Depends on:** 1.2–1.5 (code + migrator must exist before they can be built into images). · **Checkpoint:** `docker-compose up` brings up postgres → migrator → api in order, and `GET /health` is green.

### 1.6.1 — Dockerfile for the API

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

### 1.6.2 — docker-compose.yml

Create `docker-compose.yml` at the repo root:

```yaml
services:
  postgres:
    image: pgvector/pgvector:pg16
    environment:
      POSTGRES_DB: document_rag
      POSTGRES_USER: postgres
      POSTGRES_PASSWORD: postgres
    ports:
      - "5432:5432"
    volumes:
      - postgres_data:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U postgres"]
      interval: 10s
      retries: 10
      start_period: 10s

  migrator:
    build:
      context: ./src/Backend
      dockerfile: Document-Rag.Migrator/Dockerfile
    depends_on:
      postgres:
        condition: service_healthy
    restart: on-failure
    environment:
      ConnectionStrings__DefaultConnection: "Host=postgres;Database=document_rag;Username=postgres;Password=postgres"

  api:
    build:
      context: ./src/Backend
      dockerfile: Document-Rag.Api/Dockerfile
    ports:
      - "5000:8080"
    depends_on:
      postgres:
        condition: service_healthy
      migrator:
        condition: service_completed_successfully
    environment:
      ASPNETCORE_ENVIRONMENT: Development
      ConnectionStrings__DefaultConnection: "Host=postgres;Database=document_rag;Username=postgres;Password=postgres"
      Ollama__BaseUrl: "http://host.docker.internal:11434"
      Ollama__EmbeddingModel: "nomic-embed-text"
      Ollama__ChatModel: "phi4-mini"
      FileStorage__UploadPath: "/app/uploads"

volumes:
  postgres_data:
```

> Grafana Alloy / Loki / Grafana services are added in Phase 6 alongside the logging work — kept out of Phase 1 so the core stack stays minimal until there's something worth dashboarding.

### 1.6.3 — Bring the stack up

`docker-compose up` starts the containers in dependency order: `postgres` (waits until healthy) → `migrator` (applies schema, exits 0) → `api` (waits for migrator to complete successfully). Ollama runs on the host; the API container reaches it via `host.docker.internal:11434`.
