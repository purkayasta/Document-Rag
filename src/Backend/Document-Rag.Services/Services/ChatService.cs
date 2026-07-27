using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Agents.AI;
using Pgvector;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Models;
using Document_Rag.Services.Options;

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

public class ChatService(
    AppDbContext db,
    ISessionService sessionService,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    AIAgent agent,
    VectorSearchService vectorSearch,
    PromptBuilder promptBuilder,
    IOptions<OllamaOptions> ollamaOptions,
    IOptions<RagOptions> ragOptions,
    ILogger<ChatService> logger) : IChatService
{
    public async IAsyncEnumerable<ChatStreamEvent> StreamAnswerAsync(long sessionId, string content,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions.FindAsync([sessionId], cancellationToken);
        if (session is null) yield break;

        logger.LogInformation("Message received in session {SessionId} ({SessionName})", sessionId, session.Title);

        var priorMessages = await sessionService.GetMessagesAsync(sessionId, cancellationToken) ?? [];

        await sessionService.AddMessageAsync(sessionId, MessageRole.User, content, cancellationToken: cancellationToken);

        var embeddingResult = await embeddingGenerator.GenerateAsync([content], cancellationToken: cancellationToken);
        var queryVector = new Vector(embeddingResult[0].Vector.ToArray());
        var searchTokens = (int?)embeddingResult.Usage?.InputTokenCount;

        var chunks = await vectorSearch.SearchAsync(queryVector, cancellationToken);
        var turnContext = promptBuilder.BuildTurnContext(chunks);

        if (turnContext is null)
        {
            var noContextMsg = await sessionService.AddMessageAsync(
                sessionId,
                MessageRole.Assistant,
                "I couldn't find relevant information in the uploaded documents to answer that question.",
                searchTokens: searchTokens,
                cancellationToken: cancellationToken);

            yield return new ChatCompleted(noContextMsg.Id, NoContext: true, SearchTokens: searchTokens);
            yield break;
        }

        var budgetChars = ragOptions.Value.MaxHistoryTokens * 4;
        var messages = new List<ChatMessage>();
        foreach (var m in Enumerable.Reverse(priorMessages))
        {
            budgetChars -= m.Content.Length;
            if (budgetChars < 0) break;
            messages.Add(new ChatMessage(
                m.Role == MessageRole.User ? ChatRole.User : ChatRole.Assistant, m.Content));
        }
        messages.Reverse();
        messages.Add(new ChatMessage(ChatRole.User, $"{turnContext.Text}\n\nQuestion: {content}"));

        var runOptions = new ChatClientAgentRunOptions(new ChatOptions
        {
            MaxOutputTokens = ragOptions.Value.ReservedAnswerTokens,
            AdditionalProperties = new() { ["num_ctx"] = ollamaOptions.Value.NumCtx }
        });

        var agentSession = await agent.CreateSessionAsync(cancellationToken);
        var fullResponse = new StringBuilder();
        int? promptTokens = null;
        int? completionTokens = null;

        await foreach (var update in agent.RunStreamingAsync(messages, agentSession, runOptions, cancellationToken))
        {
            foreach (var usage in update.Contents.OfType<UsageContent>())
            {
                if (usage.Details.InputTokenCount is { } inp) promptTokens = (int)inp;
                if (usage.Details.OutputTokenCount is { } outp) completionTokens = (int)outp;
            }

            if (string.IsNullOrEmpty(update.Text)) continue;
            fullResponse.Append(update.Text);
            yield return new ChatToken(update.Text);
        }

        var citations = turnContext.Chunks
            .GroupBy(c => (c.DocumentId, c.FileName))
            .Select(g => new CitationInput(g.Key.DocumentId, g.Key.FileName, 1 - g.Min(c => c.Distance)))
            .OrderByDescending(c => c.Relevance)
            .ToList();

        var assistantMessage = await sessionService.AddMessageAsync(
            sessionId, MessageRole.Assistant, fullResponse.ToString(), promptTokens, completionTokens, citations, searchTokens,
            cancellationToken);

        logger.LogInformation("Streamed answer for session {SessionId} ({SessionName}, {Length} chars)", sessionId, session.Title, fullResponse.Length);

        yield return new ChatCompleted(assistantMessage.Id, NoContext: false, promptTokens, completionTokens, citations, searchTokens);

        if (session.Title == "New Conversation")
            _ = GenerateSessionTitleAsync(session, content);
    }

    private async Task GenerateSessionTitleAsync(Session session, string firstQuestion)
    {
        try
        {
            var titleSession = await agent.CreateSessionAsync();
            var result = await agent.RunAsync(
                "Generate a concise 4-6 word title for a conversation that starts with the following question. " +
                "Return ONLY the title. No quotes, no punctuation at the end.\n\n" + firstQuestion,
                titleSession);

            var title = result.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(title))
            {
                var trimmedTitle = title[..Math.Min(title.Length, 100)];
                await sessionService.RenameSessionAsync(session.Id, trimmedTitle);
                logger.LogInformation("Generated title for session {SessionId} ({SessionName})", session.Id, trimmedTitle);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Title generation failed for session {SessionId} ({SessionName}) — staying as \"New Conversation\".", session.Id, session.Title);
        }
    }
}
