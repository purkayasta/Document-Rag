namespace Document_Rag.Api.Logging;

using System.Globalization;
using Document_Rag.Services.Logging;
using Document_Rag.Services.Models.Logging;
using Serilog.Events;
using Serilog.Parsing;
using Serilog.Core;

/// <summary>
/// Serilog sink that copies every log event into the <see cref="LogBuffer"/> behind the live log stream,
/// keeping its structure: the message split into text and property values, and every property's raw value.
/// </summary>
public sealed class LogBufferSink(LogBuffer buffer) : ILogEventSink
{
    private const string CategoryProperty = "SourceContext";

    public void Emit(LogEvent logEvent)
    {
        var properties = logEvent.Properties
            .Where(p => p.Key != CategoryProperty)
            .ToDictionary(p => p.Key, p => FormatValue(p.Value));

        var sessionId = properties.TryGetValue("SessionId", out var sid) && long.TryParse(sid, out var parsedSessionId)
            ? parsedSessionId
            : (long?)null;

        buffer.Append(new LogEntry(
            Sequence: 0,
            logEvent.Timestamp,
            logEvent.Level.ToString(),
            logEvent.Properties.TryGetValue(CategoryProperty, out var source) ? FormatValue(source) : string.Empty,
            logEvent.RenderMessage(CultureInfo.InvariantCulture),
            GetSegments(logEvent),
            properties,
            logEvent.Exception?.ToString(),
            sessionId,
            properties.GetValueOrDefault("SessionName")));
    }

    /// <summary>The message template's tokens, each rendered the way it appears in the message.</summary>
    private static List<LogSegment> GetSegments(LogEvent logEvent)
    {
        var segments = new List<LogSegment>();
        foreach (var token in logEvent.MessageTemplate.Tokens)
        {
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            token.Render(logEvent.Properties, writer, CultureInfo.InvariantCulture);
            var text = writer.ToString();
            segments.Add(token is PropertyToken property && logEvent.Properties.ContainsKey(property.PropertyName)
                ? new LogSegment(text, property.PropertyName)
                : new LogSegment(text));
        }
        return segments;
    }

    /// <summary>Plain text for a property value: scalars unquoted, structures in Serilog's notation.</summary>
    private static string FormatValue(LogEventPropertyValue value) => value switch
    {
        ScalarValue { Value: null } => "null",
        ScalarValue { Value: IFormattable formattable } => formattable.ToString(null, CultureInfo.InvariantCulture),
        ScalarValue scalar => scalar.Value.ToString() ?? string.Empty,
        _ => value.ToString()
    };
}
