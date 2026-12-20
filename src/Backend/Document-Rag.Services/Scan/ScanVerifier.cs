using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Document_Rag.Services.Models.Scan;

namespace Document_Rag.Services.Scan;

public interface IScanVerifier
{
    /// <summary>Judges whether one document satisfies the question; null when it could not be evaluated (invalid reply, timeout, model error).</summary>
    Task<ScanVerdict?> VerifyAsync(string question, ScanCandidate candidate, CancellationToken cancellationToken = default);
}

public sealed class ScanVerifier(IChatClient chatClient, ILogger<ScanVerifier> logger) : IScanVerifier
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(90);

    private const string Instructions =
        """
        You check one document against a question, using only the excerpts given. Reply with ONLY a JSON object, no other text:
        {"matches": true or false, "evidence": "a short quote or statement from the excerpts", "value": "the number or short text the question asks for, or null"}
        "matches" is true only when the excerpts clearly satisfy the question.
        """;

    public async Task<ScanVerdict?> VerifyAsync(string question, ScanCandidate candidate, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CallTimeout);

        try
        {
            var input = $"Question: {question}\n\nDocument: {candidate.FileName}\n\nExcerpts:\n{string.Join("\n\n", candidate.Snippets)}";
            var response = await chatClient.GetResponseAsync(
                [new ChatMessage(ChatRole.System, Instructions), new ChatMessage(ChatRole.User, input)],
                new ChatOptions { Temperature = 0 },
                timeout.Token);

            var verdict = ScanJsonParser.ParseVerdict(response.Text);
            if (verdict is null) logger.LogWarning("Verifier reply for {FileName} was not valid JSON", candidate.FileName);
            return verdict;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not evaluate {FileName}", candidate.FileName);
            return null;
        }
    }
}
