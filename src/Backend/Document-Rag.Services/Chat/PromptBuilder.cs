using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Models.Chat;
using Document_Rag.Services.Models.Retrieval;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Chat;

public interface IPromptBuilder
{
    /// <summary>Formats the retrieved (already relevance-filtered) chunks as context for the current turn; null when there are none.</summary>
    TurnContext? BuildTurnContext(IReadOnlyList<ChunkSearchResult> chunks);

    /// <summary>
    /// Builds the message list sent to the model: budget-trimmed history followed by the context-grounded question.
    /// Answers that cite a document no longer available are left out of the history, along with their questions.
    /// </summary>
    List<ChatMessage> BuildConversation(IReadOnlyList<Message> priorMessages, TurnContext turnContext, string question);
}

public sealed class PromptBuilder(IOptions<RagOptions> ragOptions, ILogger<PromptBuilder> logger) : IPromptBuilder
{
    public const string StaticInstructions =
        """
        You are a retrieval-augmented assistant. Answer strictly from the provided context.
        If the context does not contain the answer, say you don't know — never use outside knowledge
        or fabricate. Do not mention file names, sources, or relevance scores in your answer;
        sources are shown to the user separately.
        Format answers in Markdown: use **bold** for key terms, bullet or numbered lists for steps,
        and fenced code blocks with a language tag for any code.
        """;

    public const string NoContextAnswer =
        "I couldn't find relevant information in the uploaded documents to answer that question.";

    public TurnContext? BuildTurnContext(IReadOnlyList<ChunkSearchResult> chunks)
    {
        if (chunks.Count == 0)
        {
            logger.LogInformation("No relevant chunks — short-circuiting the agent call");
            return null;
        }

        var sourceNames = chunks.Select(c => c.FileName).Distinct().ToList();
        logger.LogInformation("{ChunkCount} chunks from {Sources}", chunks.Count, sourceNames);

        // Distances exist only for chunks the vector search found; keyword-only chunks carry no distance.
        var distances = chunks.Where(c => c.Distance is not null).Select(c => c.Distance!.Value).ToList();
        var avgDistance = distances.Count > 0 ? distances.Average() : (double?)null;
        var isMultiSource = sourceNames.Count > 1;

        var confidenceFrame = avgDistance switch
        {
            null => "The following document excerpts match the question's keywords.",
            <= 0.2 => "The following document excerpts directly answer the question.",
            <= 0.35 => "The following document excerpts are relevant to the question.",
            _ => "The following document excerpts may be loosely related. Answer cautiously."
        };

        var synthesisInstruction = isMultiSource
            ? $"Synthesise information across these documents: {string.Join(", ", sourceNames)}."
            : $"Answer based on: {sourceNames[0]}.";

        var sb = new StringBuilder();
        sb.AppendLine(confidenceFrame);
        sb.AppendLine(synthesisInstruction);
        sb.AppendLine();
        sb.AppendLine("Document excerpts (ordered by relevance, most relevant first):");
        sb.AppendLine();
        foreach (var chunk in chunks)
        {
            var label = string.IsNullOrWhiteSpace(chunk.HeadingPath) ? chunk.FileName : $"{chunk.FileName} > {chunk.HeadingPath}";
            sb.AppendLine($"--- [{label}] ---");
            sb.AppendLine(chunk.Content);
            sb.AppendLine();
        }

        return new TurnContext(sb.ToString(), chunks);
    }

    public List<ChatMessage> BuildConversation(IReadOnlyList<Message> priorMessages, TurnContext turnContext, string question)
    {
        var budgetChars = ragOptions.Value.MaxHistoryTokens * 4;
        var conversation = new List<ChatMessage>();
        foreach (var message in Enumerable.Reverse(WithoutUnavailableSources(priorMessages)))
        {
            budgetChars -= message.Content.Length;
            if (budgetChars < 0) break;
            conversation.Add(new ChatMessage(message.Role == MessageRole.User ? ChatRole.User : ChatRole.Assistant, message.Content));
        }
        conversation.Reverse();
        conversation.Add(new ChatMessage(ChatRole.User, $"{turnContext.Text}\n\nQuestion: {question}"));
        return conversation;
    }

    // A citation loses its document id when the document is deleted or replaced. An answer whose sources are all gone
    // must not reach the model again; one that still cites an available document keeps its place in the history.
    private static List<Message> WithoutUnavailableSources(IReadOnlyList<Message> messages)
    {
        var kept = new List<Message>(messages.Count);
        foreach (var message in messages)
        {
            if (message.Role == MessageRole.Assistant && message.Citations.Count > 0 && message.Citations.All(c => c.DocumentId is null))
            {
                if (kept is [.., { Role: MessageRole.User }]) kept.RemoveAt(kept.Count - 1);
                continue;
            }
            kept.Add(message);
        }
        return kept;
    }
}
