using System.Globalization;
using System.Text;
using Document_Rag.Services.Models.Scan;
using Document_Rag.Services.Models.Sessions;
using Document_Rag.Services.Retrieval;

namespace Document_Rag.Services.Scan;

/// <summary>Builds the scan answer in code: counts, ordering and wording are never left to a model. Pure.</summary>
public static class ScanResultBuilder
{
    private const int MaxEvidenceChars = 200;

    /// <summary>The result for a presence-only question: every search match is listed, none was read individually.</summary>
    public static ScanResult BuildPresenceResult(IReadOnlyList<ScanCandidate> candidates)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"**{candidates.Count} document(s)** matched the search.").AppendLine();
        foreach (var c in candidates)
            sb.AppendLine($"- **{c.FileName}** — {Shorten(c.Snippets.FirstOrDefault())}");

        sb.AppendLine().AppendLine("**Coverage**")
            .AppendLine($"- Documents matched by the search: {candidates.Count}")
            .AppendLine("- Documents were not read individually, so matches are search hits and may include false positives.");

        return new ScanResult(sb.ToString().TrimEnd(), [.. candidates.Select(ToCitation)]);
    }

    /// <summary>The result for a question that needs reading: confirmed matches with evidence plus the coverage counts.</summary>
    /// <param name="totalMatched">All documents the search matched, including those beyond the verification cap.</param>
    /// <param name="findings">The documents that were sent to the verifier.</param>
    /// <param name="verifyCap">The most documents verified in one scan.</param>
    public static ScanResult BuildReadingResult(int totalMatched, IReadOnlyList<ScanFinding> findings, int verifyCap)
    {
        var confirmed = SortConfirmed([.. findings.Where(f => f.Verdict is { Matches: true })]);
        var unevaluable = findings.Count(f => f.Verdict is null);
        var verified = findings.Count - unevaluable;
        var unverified = totalMatched - findings.Count;

        var sb = new StringBuilder();
        sb.AppendLine($"**{confirmed.Count} document(s)** match.").AppendLine();
        foreach (var f in confirmed)
        {
            var verdict = f.Verdict!;
            var value = verdict.Value is { } v ? $" (value: {v})" : "";
            sb.AppendLine($"- **{f.Candidate.FileName}**{value} — {Shorten(verdict.Evidence)}");
        }

        sb.AppendLine().AppendLine("**Coverage**")
            .AppendLine($"- Documents matched by the search: {totalMatched}")
            .AppendLine($"- Verified by reading: {verified}")
            .AppendLine($"- Matched but not verified (limit of {verifyCap} per scan): {unverified}")
            .AppendLine($"- Could not be evaluated: {unevaluable}");

        return new ScanResult(sb.ToString().TrimEnd(), [.. confirmed.Select(f => ToCitation(f.Candidate))]);
    }

    // Orders by the extracted value (highest first) only when every confirmed document has a numeric one.
    private static List<ScanFinding> SortConfirmed(List<ScanFinding> confirmed)
    {
        var numbers = confirmed.Select(f => TryParseNumber(f.Verdict!.Value)).ToList();
        if (confirmed.Count == 0 || numbers.Any(n => n is null)) return confirmed;

        return [.. confirmed.Zip(numbers).OrderByDescending(p => p.Second).Select(p => p.First)];
    }

    private static double? TryParseNumber(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static CitationInput ToCitation(ScanCandidate c) =>
        new(c.DocumentId, c.FileName, ChunkSelection.ToRelevance(c.BestDistance));

    private static string Shorten(string? text)
    {
        var flat = (text ?? "").ReplaceLineEndings(" ").Trim();
        return flat.Length <= MaxEvidenceChars ? flat : flat[..MaxEvidenceChars] + "…";
    }
}
