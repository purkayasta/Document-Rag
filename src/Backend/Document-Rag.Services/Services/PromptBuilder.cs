using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Services;

public class PromptBuilder(IOptions<RagOptions> ragOptions, ILogger<PromptBuilder> logger)
{
    public const string StaticInstructions =
        """
        You are a retrieval-augmented assistant. Answer strictly from the provided context.
        If the context does not contain the answer, say you don't know — never use outside knowledge
        or fabricate. Cite every claim with [Source: filename].
        """;

    private float RelevanceThreshold => ragOptions.Value.RelevanceThreshold;

    public TurnContext? BuildTurnContext(IReadOnlyList<ChunkSearchResult> rawChunks)
    {
        var chunks = rawChunks.Where(c => c.Distance <= RelevanceThreshold).ToList();
        if (chunks.Count == 0)
        {
            logger.LogInformation("No chunks passed the relevance threshold — short-circuiting the agent call");
            return null;
        }

        var sourceNames = chunks.Select(c => c.FileName).Distinct().ToList();
        var avgDistance = chunks.Average(c => c.Distance);
        var isMultiSource = sourceNames.Count > 1;

        var confidenceFrame = avgDistance switch
        {
            <= 0.2 => "The following document excerpts directly answer the question.",
            <= 0.35 => "The following document excerpts are relevant to the question.",
            _ => "The following document excerpts may be loosely related. Answer cautiously."
        };

        var synthesisInstruction = isMultiSource
            ? $"Synthesise information across these documents: {string.Join(", ", sourceNames)}."
            : $"Answer based on: {sourceNames[0]}.";

        var sb = new StringBuilder();
        sb.AppendLine(confidenceFrame);
        sb.AppendLine(synthesisInstruction);
        sb.AppendLine();
        sb.AppendLine("Document excerpts (ordered by relevance, most relevant first):");
        sb.AppendLine();
        foreach (var chunk in chunks)
        {
            sb.AppendLine($"--- [{chunk.FileName}] (relevance: {1 - chunk.Distance:P0}) ---");
            sb.AppendLine(chunk.Content);
            sb.AppendLine();
        }

        return new TurnContext(sb.ToString(), chunks);
    }
}

public record TurnContext(string Text, IReadOnlyList<ChunkSearchResult> Chunks);
