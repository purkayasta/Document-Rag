using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

/// <summary>Ollama adapter built on OllamaSharp, whose <see cref="OllamaApiClient"/> is both the chat client and the embedding generator.</summary>
public sealed class OllamaAiProvider(IOptions<AiOptions> options, IHttpClientFactory httpFactory) : IAiProvider
{
    // OllamaSharp copies AdditionalProperties entries named after Ollama options into the request's "options" object.
    private const string ContextWindowProperty = "num_ctx";

    private readonly AiOptions ai = options.Value;

    public IChatClient CreateChatClient(string model) =>
        new ChatClientBuilder(CreateOllamaClient(model))
            .ConfigureOptions(o => (o.AdditionalProperties ??= new())[ContextWindowProperty] = ai.ContextWindowTokens)
            .Build();

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(string model) =>
        new EmbeddingGeneratorBuilder<string, Embedding<float>>(CreateOllamaClient(model))
            .ConfigureOptions(o => (o.AdditionalProperties ??= new())[ContextWindowProperty] = ai.ContextWindowTokens)
            .Build();

    public async Task<IReadOnlyList<string>> GetAvailableModelNamesAsync(CancellationToken cancellationToken = default)
    {
        var models = await CreateOllamaClient(defaultModel: "").ListLocalModelsAsync(cancellationToken);
        return [.. models.Select(m => m.Name)];
    }

    private OllamaApiClient CreateOllamaClient(string defaultModel)
    {
        var http = httpFactory.CreateClient();
        http.BaseAddress = new Uri(ai.BaseUrl);
        // Local generation on modest hardware can outlast HttpClient's 100 s default; callers bound requests via cancellation tokens.
        http.Timeout = Timeout.InfiniteTimeSpan;
        return new OllamaApiClient(http, defaultModel);
    }
}
