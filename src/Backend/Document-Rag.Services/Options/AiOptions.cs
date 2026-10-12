namespace Document_Rag.Services.Options;

public sealed class AiOptions
{
    public string Provider { get; set; } = "ollama";
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string ChatModel { get; set; } = "phi4-mini";
    public string EnrichmentModel { get; set; } = string.Empty;
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    public int ContextWindowTokens { get; set; } = 8192;
    public string EmbeddingDocumentPrefix { get; set; } = string.Empty;
    public string EmbeddingQueryPrefix { get; set; } = string.Empty;

    /// <summary>The model used for summaries and facts: the enrichment model, or the chat model when unset.</summary>
    public string EffectiveEnrichmentModel => string.IsNullOrWhiteSpace(EnrichmentModel) ? ChatModel : EnrichmentModel;
}
