namespace Document_Rag.Services.Models.Logging;

/// <param name="Sequence">Position in the log, assigned by <c>LogBuffer</c> when the entry is appended.</param>
/// <param name="Message">The fully rendered message.</param>
/// <param name="Segments">The same message split into literal text and property values, so a UI can highlight values.</param>
/// <param name="Properties">Every property of the event (raw values as text), except the category and the group.</param>
/// <param name="Group">"Application" or "System", so a UI can split what the app does from health checks, polling and framework noise.</param>
public sealed record LogEntry(
    long Sequence,
    DateTimeOffset Timestamp,
    string Level,
    string Category,
    string Message,
    IReadOnlyList<LogSegment> Segments,
    IReadOnlyDictionary<string, string> Properties,
    string? Exception,
    long? SessionId,
    string? SessionName,
    string Group);

/// <summary>A piece of a rendered log message: literal text, or a property value when <paramref name="Property"/> is set.</summary>
/// <param name="Text">The text as it appears in the message (formatting applied).</param>
/// <param name="Property">The property name, or null for literal text.</param>
public sealed record LogSegment(string Text, string? Property = null);
