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
    private const string ApplicationNamespacePrefix = "Document_Rag.";

    public void Emit(LogEvent logEvent)
    {
        var properties = logEvent.Properties
            .Where(p => p.Key is not (CategoryProperty or LogGroups.PropertyName))
            .ToDictionary(p => p.Key, p => FormatValue(p.Value));

        var sessionId = properties.TryGetValue("SessionId", out var sid) && long.TryParse(sid, out var parsedSessionId)
            ? parsedSessionId
            : (long?)null;

        var category = logEvent.Properties.TryGetValue(CategoryProperty, out var source) ? FormatValue(source) : string.Empty;

        buffer.Append(new LogEntry(
            Sequence: 0,
            logEvent.Timestamp,
            logEvent.Level.ToString(),
            category,
            logEvent.RenderMessage(CultureInfo.InvariantCulture),
            GetSegments(logEvent),
            properties,
            logEvent.Exception?.ToString(),
            sessionId,
            properties.GetValueOrDefault("SessionName"),
            GetGroup(logEvent, category)));
    }

    /// <summary>
    /// An explicit LogGroup property wins (request lines set it); otherwise the app's own code is Application and
    /// framework/library logs (ASP.NET Core, EF Core, Npgsql…) are System.
    /// </summary>
    private static string GetGroup(LogEvent logEvent, string category) =>
        logEvent.Properties.TryGetValue(LogGroups.PropertyName, out var group) && FormatValue(group) is LogGroups.System or LogGroups.Application
            ? FormatValue(group)
            : category.StartsWith(ApplicationNamespacePrefix, StringComparison.Ordinal) ? LogGroups.Application : LogGroups.System;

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
