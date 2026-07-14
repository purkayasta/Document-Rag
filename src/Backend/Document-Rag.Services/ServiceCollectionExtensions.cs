namespace Document_Rag.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Agents.AI;
using Npgsql;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Options;
using Document_Rag.Services.Services;
using Document_Rag.Services.Services.Converters;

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
        // EF model — HasPostgresEnum (AppDbContext) tells EF; MapEnum tells the driver how to (de)serialize it.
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

        // Plain HttpClient for the health check (GET /api/tags — see HealthEndpoints).
        services.AddHttpClient();

        var chatClient = new OllamaChatClient(ollamaOptions.BaseUrl, modelId: ollamaOptions.ChatModel);

        services.AddChatClient(chatClient);

        services.AddEmbeddingGenerator(
            new OllamaEmbeddingGenerator(ollamaOptions.BaseUrl, modelId: ollamaOptions.EmbeddingModel));

        // Microsoft Agent Framework — wraps the same chat client. Static, hard-anti-hallucination
        // rules live in `instructions` (never change per-turn); per-turn RAG context is passed
        // alongside the user message at RunStreamingAsync time (Phase 3).
        // MAF 1.13.0: the IChatClient→agent factory is AsAIAgent (the plan's CreateAIAgent name predates this release).
        services.AddSingleton<AIAgent>(_ => chatClient.AsAIAgent(
            instructions: PromptBuilder.StaticInstructions));

        // Distributed cache — in-memory for now, swap to Redis by one line change
        services.AddDistributedMemoryCache();

        // Services — Phase 2
        services.AddScoped<IChunkingService, ChunkingService>();
        services.AddScoped<DocumentConverterService>();
        services.AddScoped<IFileStorageService, FileStorageService>();
        services.AddScoped<DocumentIngestionService>();
        services.AddScoped<TagGenerationService>();

        // Services — Phase 3
        services.AddScoped<VectorSearchService>();
        services.AddSingleton<PromptBuilder>();   // stateless; StaticInstructions also read at agent-creation time above
        services.AddScoped<IEnumerable<IDocumentConverter>>(_ => new IDocumentConverter[]
        {
            new PdfConverter(),
            new DocxConverter(),
            new PlainTextConverter(),
            new MarkdownConverter()
        });

        return services;
    }
}
