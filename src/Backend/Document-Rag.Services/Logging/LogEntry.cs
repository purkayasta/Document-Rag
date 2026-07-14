namespace Document_Rag.Services.Logging;

// Shape the app's own /logs page consumes; independent of the OTLP LogRecord shipped to Loki.
public record LogEntry(
    long Sequence,             // monotonically increasing — used as the polling cursor
    DateTimeOffset Timestamp,
    string Level,              // "Information", "Warning", "Error", ...
    string Category,           // the ILogger<T> category
    string Message,
    string? Exception);
