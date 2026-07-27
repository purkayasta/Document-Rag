namespace Document_Rag.Services.Logging;

public record LogEntry(
    long Sequence,
    DateTimeOffset Timestamp,
    string Level,
    string Category,
    string Message,
    string? Exception,
    long? SessionId,
    string? SessionName);
