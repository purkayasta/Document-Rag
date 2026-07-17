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
public sealed record ChatCompleted(long MessageId, bool NoContext, int? PromptTokens = null, int? CompletionTokens = null) : ChatStreamEvent;

public interface IChatService
{
    IAsyncEnumerable<ChatStreamEvent> StreamAnswerAsync(long sessionId, string content);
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
    public async IAsyncEnumerable<ChatStreamEvent> StreamAnswerAsync(long sessionId, string content)
    {
        var session = await db.Sessions.FindAsync(sessionId);
        if (session is null) yield break;

        logger.LogInformation("Message received in session {SessionId}", sessionId);

        var priorMessages = await sessionService.GetMessagesAsync(sessionId) ?? [];

        await sessionService.AddMessageAsync(sessionId, MessageRole.User, content);

        var embedding = await embeddingGenerator.GenerateVectorAsync(content);
        var queryVector = new Vector(embedding.ToArray());

        var chunks = await vectorSearch.SearchAsync(queryVector);
        var turnContext = promptBuilder.BuildTurnContext(chunks);

        if (turnContext is null)
        {
            var noContextMsg = await sessionService.AddMessageAsync(
                sessionId,
                MessageRole.Assistant,
                "I couldn't find relevant information in the uploaded documents to answer that question.");

            yield return new ChatCompleted(noContextMsg.Id, NoContext: true);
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
        messages.Add(new ChatMessage(ChatRole.User, $"{turnContext}\n\nQuestion: {content}"));

        var runOptions = new ChatClientAgentRunOptions(new ChatOptions
        {
            MaxOutputTokens = ragOptions.Value.ReservedAnswerTokens,
            AdditionalProperties = new() { ["num_ctx"] = ollamaOptions.Value.NumCtx }
        });

        var agentSession = await agent.CreateSessionAsync();
        var fullResponse = new StringBuilder();
        int? promptTokens = null;
        int? completionTokens = null;

        await foreach (var update in agent.RunStreamingAsync(messages, agentSession, runOptions))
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

        var assistantMessage = await sessionService.AddMessageAsync(
            sessionId, MessageRole.Assistant, fullResponse.ToString(), promptTokens, completionTokens);

        logger.LogInformation("Streamed answer for session {SessionId} ({Length} chars)", sessionId, fullResponse.Length);

        yield return new ChatCompleted(assistantMessage.Id, NoContext: false, promptTokens, completionTokens);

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
                await sessionService.RenameSessionAsync(session.Id, title[..Math.Min(title.Length, 100)]);
                logger.LogInformation("Generated title for session {SessionId}", session.Id);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Title generation failed for session {SessionId} — staying as \"New Conversation\".", session.Id);
        }
    }
}
