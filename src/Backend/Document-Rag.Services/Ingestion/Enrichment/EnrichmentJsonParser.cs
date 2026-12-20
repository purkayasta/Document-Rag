using System.Text.Json;
using Document_Rag.Services.Models.Ingestion;

namespace Document_Rag.Services.Ingestion.Enrichment;

/// <summary>Parses and normalises the enrichment model's JSON reply. Pure.</summary>
public static class EnrichmentJsonParser
{
    public const int MaxFacts = 20;

    private sealed record Payload(string? Summary, List<string>? Facts);

    /// <summary>Parses <c>{ "summary": "...", "facts": ["..."] }</c>, tolerating code fences and prose around it; null when unusable.</summary>
    public static DocumentEnrichment? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return null;

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(raw[start..(end + 1)], JsonSerializerOptions.Web);
            if (payload is null) return null;

            var summary = payload.Summary?.Trim();
            return new DocumentEnrichment(string.IsNullOrEmpty(summary) ? null : summary, MergeFacts([payload.Facts ?? []]));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Merges fact lists in order, trimming, dropping blanks and case-insensitive duplicates, capped at <see cref="MaxFacts"/>.</summary>
    public static IReadOnlyList<string> MergeFacts(IEnumerable<IEnumerable<string>> factLists) =>
        [.. factLists
            .SelectMany(f => f)
            .Select(f => f?.Trim() ?? string.Empty)
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxFacts)];
}
