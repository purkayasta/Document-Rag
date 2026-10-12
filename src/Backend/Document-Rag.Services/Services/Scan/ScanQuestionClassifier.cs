using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Document_Rag.Services.Services;

public interface IScanQuestionClassifier
{
    /// <summary>
    /// Decides whether a scan question needs documents to be read (numbers, comparisons, negation, seniority)
    /// or only needs to know whether something is present. Anything unclear counts as presence only.
    /// </summary>
    Task<bool> NeedsReadingAsync(string question, CancellationToken cancellationToken = default);
}

public sealed class ScanQuestionClassifier(IChatClient chatClient, ILogger<ScanQuestionClassifier> logger) : IScanQuestionClassifier
{
    private const string Instructions =
        """
        You classify questions asked over a collection of documents. Reply with ONLY a JSON object, no other text:
        {"needsReading": true} or {"needsReading": false}
        Use false when the question only asks which documents mention or contain something (presence).
        Use true when answering requires reading and judging the content: numbers, amounts, durations, comparisons,
        thresholds, negation, or levels such as seniority.
        """;

    public async Task<bool> NeedsReadingAsync(string question, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await chatClient.GetResponseAsync(
                [new ChatMessage(ChatRole.System, Instructions), new ChatMessage(ChatRole.User, question)],
                new ChatOptions { Temperature = 0 },
                cancellationToken);
            return ScanJsonParser.ParseNeedsReading(response.Text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Scan classification failed; treating the question as presence only");
            return false;
        }
    }
}
