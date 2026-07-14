namespace Document_Rag.Services.Logging;

using OpenTelemetry;
using OpenTelemetry.Logs;

// OTel processor that mirrors every emitted log record onto the in-app broadcaster,
// in parallel with (not instead of) the OTLP export to Loki.
public class BroadcastLogProcessor(LogBroadcaster broadcaster) : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord record)
    {
        broadcaster.Publish(
            record.Timestamp,
            record.LogLevel.ToString(),
            record.CategoryName ?? string.Empty,
            record.FormattedMessage ?? record.Body ?? string.Empty,
            record.Exception?.ToString());
    }
}
