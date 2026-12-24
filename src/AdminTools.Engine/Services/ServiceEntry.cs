namespace AdminTools.Engine.Services;

public enum ServiceState { Stopped, StartPending, StopPending, Running, ContinuePending, PausePending, Paused }

/// <summary>How Windows starts a service. Automatic with the delayed flag is a kind of its own, as in Windows' Services.</summary>
public enum StartKind { Boot, System, Automatic, AutomaticDelayed, Manual, Disabled }

/// <summary>One Windows service as the Services page shows it. <see cref="DependsOn"/> holds the names of the services it needs.</summary>
public sealed record ServiceEntry(
    string Name,
    string DisplayName,
    string Description,
    ServiceState State,
    StartKind Start,
    string Account,
    string Path,
    int ProcessId,
    bool CanStop,
    bool CanPause,
    IReadOnlyList<string> DependsOn)
{
    public bool IsStopped => State == ServiceState.Stopped;
}
