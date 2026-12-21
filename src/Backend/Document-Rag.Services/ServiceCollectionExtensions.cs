namespace Document_Rag.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Agents.AI;
using Npgsql;
using Document_Rag.Services.Ai;
using Document_Rag.Services.Chat;
using Document_Rag.Services.Documents;
using Document_Rag.Services.Health;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Ingestion;
using Document_Rag.Services.Ingestion.Chunking;
using Document_Rag.Services.Ingestion.Converters;
using Document_Rag.Services.Ingestion.Enrichment;
using Document_Rag.Services.Options;
using Document_Rag.Services.Retrieval;
using Document_Rag.Services.Scan;
using Document_Rag.Services.Sessions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<AiOptions>(configuration.GetSection("Ai"));
        services.Configure<FileStorageOptions>(configuration.GetSection("FileStorage"));
        services.Configure<RagOptions>(configuration.GetSection("Rag"));

        var connectionString = GetValidatedConnectionString(configuration);
        services.AddDbContext<AppDbContext>(opt =>
            opt.UseNpgsql(connectionString, AppDbContext.ConfigureProvider));

        var aiOptions = configuration.GetSection("Ai").Get<AiOptions>() ?? new AiOptions();
        var ragOptions = configuration.GetSection("Rag").Get<RagOptions>() ?? new RagOptions();

        services.AddHttpClient();

        AddAiProvider(services, aiOptions);

        services.AddChatClient(sp => sp.GetRequiredService<IAiProvider>().CreateChatClient(aiOptions.ChatModel));
        services.AddKeyedSingleton<IChatClient>(AiClientKeys.Enrichment, (sp, _) =>
            sp.GetRequiredService<IAiProvider>().CreateChatClient(aiOptions.EffectiveEnrichmentModel));
        services.AddEmbeddingGenerator(sp => sp.GetRequiredService<IAiProvider>().CreateEmbeddingGenerator(aiOptions.EmbeddingModel));

        services.AddSingleton<AIAgent>(sp => sp.GetRequiredService<IChatClient>().AsBuilder()
            .ConfigureOptions(options => options.MaxOutputTokens ??= ragOptions.ReservedAnswerTokens)
            .Build()
            .AsAIAgent(instructions: PromptBuilder.StaticInstructions));

        services.AddScoped<IChunkingService, ChunkingService>();
        services.AddScoped<DocumentConverterService>();
        services.AddScoped<IFileStorageService, FileStorageService>();
        services.AddScoped<DocumentIngestionService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentEnricher, DocumentEnricher>();
        services.AddSingleton<ChunkEmbeddingTextBuilder>();

        services.AddSingleton<IDocumentQueue, DocumentQueue>();
        services.AddSingleton<IngestionMetrics>();
        services.AddHostedService<DocumentProcessingWorker>();

        services.AddScoped<IQueryEmbedder, QueryEmbedder>();
        services.AddScoped<IVectorSearchService, VectorSearchService>();
        services.AddScoped<IKeywordSearchService, KeywordSearchService>();
        services.AddSingleton<ReciprocalRankFusion>();
        services.AddScoped<IRetrievalService, RetrievalService>();
        services.AddScoped<IScanQuestionClassifier, ScanQuestionClassifier>();
        services.AddScoped<IScanVerifier, ScanVerifier>();
        services.AddScoped<IDocumentScanService, DocumentScanService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IHealthService, HealthService>();
        services.AddSingleton<IPromptBuilder, PromptBuilder>();
        services.AddScoped<IEnumerable<IDocumentConverter>>(_ => new IDocumentConverter[]
        {
            new PdfConverter(),
            new DocxConverter(),
            new PlainTextConverter(),
            new MarkdownConverter()
        });

        return services;
    }

    // The only place a provider name is mapped to its adapter; supporting another provider means one new case here.
    // The committed appsettings.json has no password (it comes from user secrets in Development),
    // so fail at startup with an actionable message instead of a generic Npgsql auth error.
    private static string GetValidatedConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrEmpty(new NpgsqlConnectionStringBuilder(connectionString).Password))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is missing or has no password. " +
                "Set the ConnectionStrings__DefaultConnection environment variable (or user secrets in Development).");
        }

        return connectionString;
    }

    private static void AddAiProvider(IServiceCollection services, AiOptions ai)
    {
        switch (ai.Provider.ToLowerInvariant())
        {
            case "ollama":
                services.AddSingleton<IAiProvider, OllamaAiProvider>();
                break;
            default:
                throw new InvalidOperationException(
                    $"Unknown AI provider '{ai.Provider}' in configuration key 'Ai:Provider'. Supported providers: ollama.");
        }
    }
}
