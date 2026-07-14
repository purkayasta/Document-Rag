namespace Document_Rag.Services.Options;

public class RagOptions
{
    public int TopK { get; set; } = 5;
    public int MinChunkChars { get; set; } = 300;            // candidate chunks below this are merged into a neighbor
    public int MaxChunkChars { get; set; } = 2500;           // hard ceiling — force-split at nearest sentence boundary above this
    public double BreakpointPercentile { get; set; } = 0.95; // sentence-distance percentile that marks a topic-shift breakpoint
    public float RelevanceThreshold { get; set; } = 0.5f;    // cosine distance cutoff; chunks above this are discarded
    public float TagMatchThreshold { get; set; } = 0.3f;     // tag distance cutoff; tags above this are ignored in pre-filter
    public int MaxHistoryTokens { get; set; } = 3500;        // conversation-history budget; trimmed newest-first
    public int ReservedAnswerTokens { get; set; } = 1024;    // window space reserved for the model's answer (num_predict / MaxOutputTokens)
}
