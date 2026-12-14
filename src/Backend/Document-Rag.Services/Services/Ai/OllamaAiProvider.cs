using System.Net.Http.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public sealed class OllamaAiProvider(IOptions<AiOptions> options, IHttpClientFactory httpFactory) : IAiProvider
{
    private const string ContextWindowProperty = "num_ctx";

    private readonly AiOptions ai = options.Value;

    public IChatClient CreateChatClient(string model) =>
        new OllamaChatClient(ai.BaseUrl, modelId: model)
            .AsBuilder()
            .ConfigureOptions(o => (o.AdditionalProperties ??= new())[ContextWindowProperty] = ai.ContextWindowTokens)
            .Build();

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(string model) =>
        new OllamaEmbeddingGenerator(ai.BaseUrl, modelId: model)
            .AsBuilder()
            .ConfigureOptions(o => (o.AdditionalProperties ??= new())[ContextWindowProperty] = ai.ContextWindowTokens)
            .Build();

    public async Task<IReadOnlyList<string>> GetAvailableModelNamesAsync(CancellationToken cancellationToken = default)
    {
        var tags = await httpFactory.CreateClient()
            .GetFromJsonAsync<TagsResponse>($"{ai.BaseUrl}/api/tags", cancellationToken);
        return tags?.Models.Select(m => m.Name).ToList() ?? [];
    }

    private sealed record TagsResponse(List<ModelEntry> Models);
    private sealed record ModelEntry(string Name);
}
