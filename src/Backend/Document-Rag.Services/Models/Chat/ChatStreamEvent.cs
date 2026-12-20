using Document_Rag.Services.Models.Sessions;

namespace Document_Rag.Services.Models.Chat;

public abstract record ChatStreamEvent;

public sealed record ChatToken(string Content) : ChatStreamEvent;

public sealed record ChatProgress(int Checked, int Total) : ChatStreamEvent;

public sealed record ChatCompleted(
    long MessageId,
    bool NoContext,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    IReadOnlyList<CitationInput>? Citations = null,
    int? SearchTokens = null) : ChatStreamEvent;
