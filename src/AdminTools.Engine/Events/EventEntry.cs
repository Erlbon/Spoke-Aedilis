namespace AdminTools.Engine.Events;

/// <summary>Windows' event levels. Level 0 (no level set) counts as Information, as in Windows' Event Viewer.</summary>
public enum EventSeverity { Critical = 1, Error = 2, Warning = 3, Information = 4, Verbose = 5 }

/// <summary>One event as the Events page lists it. <see cref="Xml"/> is Windows' own XML of the event, for the details and for saving.</summary>
public sealed record EventEntry(
    long RecordId,
    EventSeverity Severity,
    DateTimeOffset Time,
    string Source,
    int Id,
    string Log,
    string Computer,
    string Message,
    string Xml);

/// <summary>Where events are read from: a log of this PC by its name, or a saved .evtx file.</summary>
public readonly record struct EventSource(string Path, bool IsFile)
{
    public static EventSource Log(string name) => new(name, false);
    public static EventSource File(string path) => new(path, true);
}

/// <summary>Windows refused to open the log because it needs administrator rights (the Security log, for one).</summary>
public sealed class NeedsRightsException : Exception
{
    public NeedsRightsException(string log, Exception inner) : base($"The log {log} needs administrator rights.", inner) { }
}
