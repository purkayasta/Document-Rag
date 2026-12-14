using Microsoft.Extensions.Logging;

namespace Document_Rag.Services.Services;

public sealed record IngestionStats(long Total, long Succeeded, long Failed, double RecentFailureRatio);

public sealed class IngestionMetrics(ILogger<IngestionMetrics> logger)
{
    private const int WindowSize = 20;
    private const double AlertThreshold = 0.30;
    private const int MinSamplesForAlert = 5;

    private readonly Lock _lock = new();
    private readonly Queue<bool> _window = new(WindowSize);

    private long _succeeded;
    private long _failed;

    public void RecordSuccess()
    {
        lock (_lock)
        {
            _succeeded++;
            PushOutcome(success: true);
            EvaluateAlert();
        }
    }

    public void RecordFailure()
    {
        lock (_lock)
        {
            _failed++;
            PushOutcome(success: false);
            EvaluateAlert();
        }
    }

    public IngestionStats Snapshot()
    {
        lock (_lock)
        {
            var ratio = _window.Count == 0 ? 0d : (double)CountFailures() / _window.Count;
            return new IngestionStats(_succeeded + _failed, _succeeded, _failed, ratio);
        }
    }

    private void PushOutcome(bool success)
    {
        _window.Enqueue(success);
        if (_window.Count > WindowSize)
            _window.Dequeue();
    }

    private void EvaluateAlert()
    {
        var count = _window.Count;
        if (count < MinSamplesForAlert)
            return;

        var ratio = (double)CountFailures() / count;
        if (ratio >= AlertThreshold)
            logger.LogError("Ingestion failure ratio {Ratio:P0} over last {Count} documents exceeds alert threshold {Threshold:P0}", ratio, count, AlertThreshold);
    }

    private int CountFailures()
    {
        var failures = 0;
        foreach (var success in _window)
            if (!success)
                failures++;
        return failures;
    }
}
