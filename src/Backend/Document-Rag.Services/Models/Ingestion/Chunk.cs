namespace Document_Rag.Services.Models.Ingestion;

/// <summary>A retrieval-sized piece of a document with the heading path (<c>H1 &gt; H2</c>) it sits under.</summary>
public sealed record Chunk(string? HeadingPath, string Text);
