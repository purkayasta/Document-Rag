namespace Document_Rag.Services.Models.Ingestion;

/// <summary>A whole-document description: a short summary and a list of short facts. Either may be empty.</summary>
public sealed record DocumentEnrichment(string? Summary, IReadOnlyList<string> Facts)
{
    public static DocumentEnrichment Empty { get; } = new(null, []);

    public bool IsEmpty => string.IsNullOrWhiteSpace(Summary) && Facts.Count == 0;
}
