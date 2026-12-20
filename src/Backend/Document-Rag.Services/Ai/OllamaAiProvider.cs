using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Ai;

/// <summary>Ollama adapter built on OllamaSharp, whose <see cref="OllamaApiClient"/> is both the chat client and the embedding generator.</summary>
public sealed class OllamaAiProvider(IOptions<AiOptions> options, IHttpClientFactory httpFactory) : IAiProvider
{
    // OllamaSharp copies AdditionalProperties entries named after Ollama options into the request's "options" object.
    private const string ContextWindowProperty = "num_ctx";

    // Thinking is switched off: it multiplies answer time, and scan mode makes one chat call per document.
    private const string ThinkProperty = "think";

    // Listing models is a quick metadata call; cap it so an unresponsive Ollama can't stall the health check.
    private static readonly TimeSpan ModelListTimeout = TimeSpan.FromSeconds(10);

    private readonly AiOptions ai = options.Value;

    public IChatClient CreateChatClient(string model) =>
        new ChatClientBuilder(CreateOllamaClient(model))
            .ConfigureOptions(o =>
            {
                o.AdditionalProperties ??= new();
                o.AdditionalProperties[ContextWindowProperty] = ai.ContextWindowTokens;
                o.AdditionalProperties[ThinkProperty] = false;
            })
            .Build();

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(string model) =>
        new EmbeddingGeneratorBuilder<string, Embedding<float>>(CreateOllamaClient(model))
            .ConfigureOptions(o =>
            {
                o.Dimensions = AiOptions.EmbeddingDimensions;
                (o.AdditionalProperties ??= new())[ContextWindowProperty] = ai.ContextWindowTokens;
            })
            .Build();

    public async Task<IReadOnlyList<string>> GetAvailableModelNamesAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ModelListTimeout);

        var models = await CreateOllamaClient(defaultModel: "").ListLocalModelsAsync(timeout.Token);
        return [.. models.Select(m => m.Name)];
    }

    private OllamaApiClient CreateOllamaClient(string defaultModel)
    {
        var http = httpFactory.CreateClient();
        http.BaseAddress = new Uri(ai.BaseUrl);
        // Local generation on modest hardware can outlast HttpClient's 100 s default. Calls without a user who can cancel
        // (ingestion, title generation, model listing) set their own time limit through a linked cancellation token.
        http.Timeout = Timeout.InfiniteTimeSpan;
        return new OllamaApiClient(http, defaultModel);
    }
}
