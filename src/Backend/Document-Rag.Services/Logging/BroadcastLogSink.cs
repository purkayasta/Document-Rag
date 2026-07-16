namespace Document_Rag.Services.Logging;

using Serilog.Core;
using Serilog.Events;

public class BroadcastLogSink(LogBroadcaster broadcaster) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        var category = logEvent.Properties.TryGetValue("SourceContext", out var source)
            ? source.ToString().Trim('"')
            : string.Empty;

        broadcaster.Publish(
            logEvent.Timestamp,
            logEvent.Level.ToString(),
            category,
            logEvent.RenderMessage(),
            logEvent.Exception?.ToString());
    }
}
