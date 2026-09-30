namespace Document_Rag.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Agents.AI;
using Document_Rag.Services.BackgroundServices;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Options;
using Document_Rag.Services.Services;
using Document_Rag.Services.Services.Converters;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<OllamaOptions>(configuration.GetSection("Ollama"));
        services.Configure<FileStorageOptions>(configuration.GetSection("FileStorage"));
        services.Configure<RagOptions>(configuration.GetSection("Rag"));

        services.AddDbContext<AppDbContext>(opt =>
            opt.UseNpgsql(configuration.GetConnectionString("DefaultConnection"), AppDbContext.ConfigureProvider));

        var ollamaOptions = configuration.GetSection("Ollama").Get<OllamaOptions>()!;

        services.AddHttpClient();

        var chatClient = new OllamaChatClient(ollamaOptions.BaseUrl, modelId: ollamaOptions.ChatModel);

        services.AddChatClient(chatClient);

        services.AddEmbeddingGenerator(
            new OllamaEmbeddingGenerator(ollamaOptions.BaseUrl, modelId: ollamaOptions.EmbeddingModel));

        var ragOptions = configuration.GetSection("Rag").Get<RagOptions>()!;

        services.AddSingleton<AIAgent>(_ => chatClient.AsBuilder()
            .ConfigureOptions(options =>
            {
                options.MaxOutputTokens ??= ragOptions.ReservedAnswerTokens;
                (options.AdditionalProperties ??= new())["num_ctx"] = ollamaOptions.NumCtx;
            })
            .Build()
            .AsAIAgent(instructions: PromptBuilder.StaticInstructions));

        services.AddMemoryCache();
        services.AddSingleton<ISessionCache, SessionCacheService>();

        services.AddScoped<IChunkingService, ChunkingService>();
        services.AddScoped<DocumentConverterService>();
        services.AddScoped<IFileStorageService, FileStorageService>();
        services.AddScoped<DocumentIngestionService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<TagGenerationService>();

        services.AddSingleton<IDocumentQueue, DocumentQueue>();
        services.AddSingleton<IngestionMetrics>();
        services.AddHostedService<DocumentProcessingWorker>();

        services.AddScoped<IVectorSearchService, VectorSearchService>();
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
}
