using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Agents.AI;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Services;

public abstract record ChatStreamEvent;
public sealed record ChatToken(string Content) : ChatStreamEvent;
public sealed record ChatCompleted(
    long MessageId,
    bool NoContext,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    IReadOnlyList<CitationInput>? Citations = null,
    int? SearchTokens = null) : ChatStreamEvent;

public interface IChatService
{
    /// <summary>Streams the assistant's answer to a message within the given session, grounded in retrieved document context.</summary>
    IAsyncEnumerable<ChatStreamEvent> StreamAnswerAsync(long sessionId, string content, CancellationToken cancellationToken = default);
}

public sealed class ChatService(
    ISessionService sessionService,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    AIAgent agent,
    IVectorSearchService vectorSearch,
    IPromptBuilder promptBuilder,
    ILogger<ChatService> logger) : IChatService
{
    public async IAsyncEnumerable<ChatStreamEvent> StreamAnswerAsync(long sessionId, string content,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var priorMessages = await sessionService.GetMessagesAsync(sessionId, cancellationToken);
        if (priorMessages is null) yield break;

        var startedAt = Stopwatch.GetTimestamp();
        logger.LogInformation("Message received in session {SessionId} ({HistoryCount} prior messages)", sessionId, priorMessages.Count);

        var embeddingResult = await embeddingGenerator.GenerateAsync([content], cancellationToken: cancellationToken);
        var searchTokens = (int?)embeddingResult.Usage?.InputTokenCount;

        var chunks = await vectorSearch.SearchSimilarChunksAsync(embeddingResult[0].Vector, cancellationToken);
        var turnContext = promptBuilder.BuildTurnContext(chunks);

        if (turnContext is null)
        {
            await sessionService.AddMessageAsync(sessionId, MessageRole.User, content, cancellationToken: cancellationToken);
            var noContextMsg = await sessionService.AddMessageAsync(
                sessionId,
                MessageRole.Assistant,
                PromptBuilder.NoContextAnswer,
                searchTokens: searchTokens,
                cancellationToken: cancellationToken);

            yield return new ChatCompleted(noContextMsg.Id, NoContext: true, SearchTokens: searchTokens);
            yield break;
        }

        var messages = promptBuilder.BuildConversation(priorMessages, turnContext, content);
        logger.LogInformation("Asking the model for session {SessionId} with {MessageCount} messages and {ChunkCount} chunks",
            sessionId, messages.Count, turnContext.Chunks.Count);

        var agentSession = await agent.CreateSessionAsync(cancellationToken);
        var fullResponse = new StringBuilder();
        int? promptTokens = null;
        int? completionTokens = null;

        await foreach (var update in agent.RunStreamingAsync(messages, agentSession, cancellationToken: cancellationToken))
        {
            foreach (var usage in update.Contents.OfType<UsageContent>())
            {
                if (usage.Details.InputTokenCount is { } inp) promptTokens = (int)inp;
                if (usage.Details.OutputTokenCount is { } outp) completionTokens = (int)outp;
            }

            if (string.IsNullOrEmpty(update.Text)) continue;
            if (fullResponse.Length == 0)
                logger.LogInformation("First token for session {SessionId} after {ElapsedMs:0} ms",
                    sessionId, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            fullResponse.Append(update.Text);
            yield return new ChatToken(update.Text);
        }

        var citations = turnContext.ToCitations();

        await sessionService.AddMessageAsync(sessionId, MessageRole.User, content, cancellationToken: cancellationToken);
        var assistantMessage = await sessionService.AddMessageAsync(
            sessionId, MessageRole.Assistant, fullResponse.ToString(), promptTokens, completionTokens, citations, searchTokens,
            cancellationToken);

        logger.LogInformation(
            "Streamed answer for session {SessionId}: {Length} chars, {PromptTokens} prompt / {CompletionTokens} completion tokens, {ElapsedMs:0} ms",
            sessionId, fullResponse.Length, promptTokens, completionTokens, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);

        yield return new ChatCompleted(assistantMessage.Id, NoContext: false, promptTokens, completionTokens, citations, searchTokens);
    }
}
