using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Document_Rag.Services.Services;

public interface IDocumentEnricher
{
    /// <summary>
    /// Describes a document with a short summary and facts using the enrichment model. Never fails the caller:
    /// an invalid reply, timeout or model error yields <see cref="DocumentEnrichment.Empty"/>.
    /// </summary>
    Task<DocumentEnrichment> EnrichAsync(string fileName, string markdown, CancellationToken cancellationToken = default);
}

public sealed class DocumentEnricher(
    [FromKeyedServices(AiClientKeys.Enrichment)] IChatClient chatClient,
    ILogger<DocumentEnricher> logger) : IDocumentEnricher
{
    private const int WindowChars = 8000;
    private const int MaxWindows = 10;

    private const string DescribeInstructions =
        """
        You describe documents. Read the text and reply with ONLY a JSON object, no other text:
        {"summary": "2-3 sentences saying what the document is and what it covers", "facts": ["..."]}
        "facts" holds at most 20 short, self-contained statements a reader might search for
        (names, organisations, places, dates, quantities, key attributes). Use only what the text states.
        """;

    private const string CombineInstructions =
        """
        You merge partial summaries of one document. Reply with ONLY a JSON object, no other text:
        {"summary": "2-3 sentences saying what the whole document is and what it covers"}
        """;

    public async Task<DocumentEnrichment> EnrichAsync(string fileName, string markdown, CancellationToken cancellationToken = default)
    {
        try
        {
            var windows = TextWindower.Split(markdown, WindowChars, MaxWindows);
            var parts = new List<DocumentEnrichment>();
            foreach (var window in windows)
            {
                var part = await AskAsync(DescribeInstructions, $"File name: {fileName}\n\n{window}", cancellationToken);
                if (part is not null) parts.Add(part);
            }

            if (parts.Count == 0) return DocumentEnrichment.Empty;

            var facts = EnrichmentJsonParser.MergeFacts(parts.Select(p => p.Facts));
            var summary = parts.Count == 1
                ? parts[0].Summary
                : await CombineSummariesAsync(fileName, parts, cancellationToken);

            return new DocumentEnrichment(summary, facts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Enrichment failed for {FileName}; continuing without a summary or facts", fileName);
            return DocumentEnrichment.Empty;
        }
    }

    private async Task<string?> CombineSummariesAsync(string fileName, List<DocumentEnrichment> parts, CancellationToken cancellationToken)
    {
        var partials = parts.Select(p => p.Summary).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        if (partials.Count == 0) return null;

        var combined = await AskAsync(CombineInstructions,
            $"File name: {fileName}\n\nPartial summaries:\n- {string.Join("\n- ", partials)}", cancellationToken);
        return combined?.Summary ?? partials[0];
    }

    private async Task<DocumentEnrichment?> AskAsync(string instructions, string input, CancellationToken cancellationToken)
    {
        var response = await chatClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, instructions), new ChatMessage(ChatRole.User, input)],
            new ChatOptions { Temperature = 0 },
            cancellationToken);

        var parsed = EnrichmentJsonParser.Parse(response.Text);
        if (parsed is null) logger.LogWarning("Enrichment reply was not valid JSON; ignoring it");
        return parsed;
    }
}
