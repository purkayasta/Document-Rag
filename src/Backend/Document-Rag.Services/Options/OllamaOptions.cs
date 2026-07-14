namespace Document_Rag.Services.Options;

public class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    public string ChatModel { get; set; } = "phi4-mini";
    public int NumCtx { get; set; } = 8192;   // Ollama context window per chat call
}
