namespace Document_Rag.Api.Logging;

/// <summary>
/// The two groups the Logs page divides entries into. System: health checks, status/stats polling, the log
/// stream itself, and framework/library logs. Application: everything the app does for the user.
/// </summary>
public static class LogGroups
{
    public const string Application = "Application";
    public const string System = "System";

    /// <summary>Log property that sets an entry's group explicitly; without it the category decides.</summary>
    public const string PropertyName = "LogGroup";

    /// <summary>Request header the frontend sends on background polls, so those requests count as System.</summary>
    public const string PollHeader = "X-Poll";
}

/// <summary>Endpoint metadata marking an endpoint as System (its request log lines are grouped as System).</summary>
public sealed class SystemEndpointMetadata
{
    public static readonly SystemEndpointMetadata Instance = new();

    private SystemEndpointMetadata()
    {
    }
}

public static class SystemEndpointExtensions
{
    /// <summary>Groups this endpoint's request log lines as System on the Logs page.</summary>
    public static TBuilder AsSystemEndpoint<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(SystemEndpointMetadata.Instance);
}
