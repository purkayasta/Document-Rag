namespace Document_Rag.Services.Logging;

using Serilog.Core;
using Serilog.Events;

public sealed class BroadcastLogSink(LogBroadcaster broadcaster) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        var category = logEvent.Properties.TryGetValue("SourceContext", out var source)
            ? source.ToString().Trim('"')
            : string.Empty;

        var sessionId = logEvent.Properties.TryGetValue("SessionId", out var sid) && long.TryParse(sid.ToString(), out var parsedSessionId)
            ? parsedSessionId
            : (long?)null;

        var sessionName = logEvent.Properties.TryGetValue("SessionName", out var name)
            ? name.ToString().Trim('"')
            : null;

        broadcaster.Publish(
            logEvent.Timestamp,
            logEvent.Level.ToString(),
            category,
            logEvent.RenderMessage(),
            logEvent.Exception?.ToString(),
            sessionId,
            sessionName);
    }
}
