namespace Document_Rag.Services.Options;

public sealed class RagOptions
{
    public int TopK { get; set; } = 10;
    public int MinChunkChars { get; set; } = 300;
    public int MaxChunkChars { get; set; } = 2500;
    public float RelevanceThreshold { get; set; } = 0.5f;
    public float TagMatchThreshold { get; set; } = 0.3f;
    public int MaxHistoryTokens { get; set; } = 3500;
    public int ReservedAnswerTokens { get; set; } = 1024;
}
