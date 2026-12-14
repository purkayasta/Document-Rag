using Microsoft.Extensions.AI;

namespace Document_Rag.Services.Services;

/// <summary>The only seam that knows which model provider runs the models. One implementation per provider.</summary>
public interface IAiProvider
{
    /// <summary>Creates a chat client for the model, applying the configured context window.</summary>
    IChatClient CreateChatClient(string model);

    /// <summary>Creates an embedding generator for the model, applying the configured context window.</summary>
    IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(string model);

    /// <summary>Lists the model names the provider currently has available.</summary>
    Task<IReadOnlyList<string>> GetAvailableModelNamesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Service keys for the DI registrations that share a type.</summary>
public static class AiClientKeys
{
    public const string Enrichment = "enrichment";
}
