namespace Document_Rag.Services.Options;

public sealed class AiOptions
{
    /// <summary>Length of every stored and queried vector. Fixed at compile time because it sizes the database column.</summary>
    public const int EmbeddingDimensions = 1536;

    public string Provider { get; set; } = "ollama";
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string ChatModel { get; set; } = "qwen3.5:9b-mlx";
    public string EnrichmentModel { get; set; } = string.Empty;
    public string EmbeddingModel { get; set; } = "qwen3-embedding:4b";
    public int ContextWindowTokens { get; set; } = 8192;
    public string EmbeddingDocumentPrefix { get; set; } = string.Empty;
    public string EmbeddingQueryPrefix { get; set; } = string.Empty;

    /// <summary>The model used for summaries and facts: the enrichment model, or the chat model when unset.</summary>
    public string EffectiveEnrichmentModel => string.IsNullOrWhiteSpace(EnrichmentModel) ? ChatModel : EnrichmentModel;
}
