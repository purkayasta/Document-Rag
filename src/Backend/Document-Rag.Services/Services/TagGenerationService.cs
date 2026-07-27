using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Pgvector;

namespace Document_Rag.Services.Services;

public class TagGenerationService(
    IChatClient chatClient,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    ILogger<TagGenerationService> logger)
{
    public async Task<(List<string> Tags, Vector? Centroid)> GenerateAsync(string markdown, CancellationToken cancellationToken = default)
    {
        var excerpt = markdown.Length > 2000 ? markdown[..2000] : markdown;

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are a document tagging assistant. Generate 5-10 short, descriptive tags for the document excerpt. " +
                "Tags should be 1-3 words, lowercase, and diverse (cover different aspects of the content). " +
                "Return ONLY a valid JSON array of strings. Example: [\"quarterly revenue\",\"product roadmap\",\"Q3 2025\"]"),
            new(ChatRole.User, excerpt)
        };

        var result = await chatClient.GetResponseAsync(messages, cancellationToken: cancellationToken);
        var raw = string.IsNullOrWhiteSpace(result.Text) ? "[]" : result.Text.Trim();

        var start = raw.IndexOf('[');
        var end = raw.LastIndexOf(']');
        if (start >= 0 && end > start) raw = raw[start..(end + 1)];

        List<string> tags;
        try { tags = JsonSerializer.Deserialize<List<string>>(raw) ?? []; }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Tag JSON parse failed; continuing without tags. Raw: {Raw}", raw);
            tags = [];
        }

        if (tags.Count == 0) return ([], null);

        tags = tags
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Select(t => t[..Math.Min(t.Length, 100)])
            .Distinct()
            .ToList();

        var embeddings = await embeddingGenerator.GenerateAsync(tags, cancellationToken: cancellationToken);
        var centroid = ComputeCentroid(embeddings);

        logger.LogInformation("Generated {TagCount} tags", tags.Count);
        return (tags, centroid);
    }

    private static Vector ComputeCentroid(GeneratedEmbeddings<Embedding<float>> embeddings)
    {
        var dims = embeddings[0].Vector.Length;
        var centroid = new float[dims];
        foreach (var emb in embeddings)
        {
            var span = emb.Vector.Span;
            for (var i = 0; i < dims; i++)
                centroid[i] += span[i];
        }
        for (var i = 0; i < dims; i++)
            centroid[i] /= embeddings.Count;
        return new Vector(centroid);
    }
}
