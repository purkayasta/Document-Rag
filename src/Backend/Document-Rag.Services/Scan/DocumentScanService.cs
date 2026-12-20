using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Models.Scan;
using Document_Rag.Services.Options;
using Document_Rag.Services.Retrieval;

namespace Document_Rag.Services.Scan;

public interface IDocumentScanService
{
    /// <summary>
    /// Answers a count / list / filter question across all documents with bounded model cost: an exhaustive search,
    /// one classifier call and, for questions that need reading, at most <c>Rag:VerifyMaxDocuments</c> verifier calls.
    /// Streams progress while verifying and ends with the code-built result.
    /// </summary>
    IAsyncEnumerable<ScanEvent> ScanAsync(string question, CancellationToken cancellationToken = default);
}

public sealed class DocumentScanService(
    IQueryEmbedder queryEmbedder,
    IVectorSearchService vectorSearch,
    IKeywordSearchService keywordSearch,
    ReciprocalRankFusion fusion,
    IScanQuestionClassifier classifier,
    IScanVerifier verifier,
    IOptions<RagOptions> ragOptions,
    ILogger<DocumentScanService> logger) : IDocumentScanService
{
    private const int HitCeiling = 2000;

    public async IAsyncEnumerable<ScanEvent> ScanAsync(string question, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var options = ragOptions.Value;
        var embedding = await queryEmbedder.EmbedQueryAsync(question, cancellationToken);

        // Sequential on purpose: the searches share one scoped DbContext.
        var vectorHits = await vectorSearch.SearchSimilarChunksAsync(embedding.Vector, HitCeiling, cancellationToken);
        var keywordHits = await keywordSearch.SearchChunksAsync(question, HitCeiling, cancellationToken);
        var documentMatches = await keywordSearch.SearchDocumentsAsync(question, HitCeiling, cancellationToken);

        var candidates = ScanCandidateGrouper.Group(
            fusion.Fuse([vectorHits, keywordHits]), documentMatches, options.RelevanceThreshold, options.MaxChunksPerDocument);
        logger.LogInformation("Scan matched {Count} documents", candidates.Count);

        if (candidates.Count == 0)
        {
            yield return new ScanCompleted(ScanResultBuilder.BuildPresenceResult(candidates), embedding.InputTokens);
            yield break;
        }

        if (!await classifier.NeedsReadingAsync(question, cancellationToken))
        {
            yield return new ScanCompleted(ScanResultBuilder.BuildPresenceResult(candidates), embedding.InputTokens);
            yield break;
        }

        var toVerify = candidates.Take(options.VerifyMaxDocuments).ToList();
        var findings = new List<ScanFinding>(toVerify.Count);
        yield return new ScanProgress(0, toVerify.Count);

        foreach (var candidate in toVerify)
        {
            cancellationToken.ThrowIfCancellationRequested();
            findings.Add(new ScanFinding(candidate, await verifier.VerifyAsync(question, candidate, cancellationToken)));
            yield return new ScanProgress(findings.Count, toVerify.Count);
        }

        yield return new ScanCompleted(
            ScanResultBuilder.BuildReadingResult(candidates.Count, findings, options.VerifyMaxDocuments), embedding.InputTokens);
    }
}
