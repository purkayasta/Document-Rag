using Document_Rag.Services.Models.Sessions;

namespace Document_Rag.Services.Models.Scan;

/// <summary>A document the scan's search matched, with the text the verifier reads. <paramref name="BestDistance"/> is null for keyword-only matches.</summary>
public sealed record ScanCandidate(long DocumentId, string FileName, IReadOnlyList<string> Snippets, double? BestDistance);

/// <summary>The verifier's judgement of one document. <paramref name="Value"/> is the extracted number or text when the question asks for one.</summary>
public sealed record ScanVerdict(bool Matches, string? Evidence, string? Value);

/// <param name="Verdict">Null when the document could not be evaluated.</param>
public sealed record ScanFinding(ScanCandidate Candidate, ScanVerdict? Verdict);

public sealed record ScanResult(string Markdown, IReadOnlyList<CitationInput> Citations);

public abstract record ScanEvent;
public sealed record ScanProgress(int Checked, int Total) : ScanEvent;
public sealed record ScanCompleted(ScanResult Result, int? SearchTokens) : ScanEvent;
