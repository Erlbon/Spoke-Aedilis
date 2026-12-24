using System.Diagnostics.Eventing.Reader;

namespace AdminTools.Engine.Events;

/// <summary>A log of this PC. <see cref="Count"/> is null when Windows would not say how many events it holds without
/// administrator rights, as for the Security log.</summary>
public sealed record LogInfo(string Name, long? Count);

public static class EventCatalogue
{
    /// <summary>The logs of this PC that hold events, and those that need administrator rights to say. Windows has well over a
    /// thousand logs and most are empty, so this can take a few seconds.</summary>
    public static IReadOnlyList<LogInfo> ListWithEvents()
    {
        var logs = new List<LogInfo>();
        using var session = new EventLogSession();
        foreach (string name in session.GetLogNames())
        {
            try
            {
                long? count = session.GetLogInformation(name, PathType.LogName).RecordCount;
                if (count > 0) logs.Add(new LogInfo(name, count));
            }
            catch (UnauthorizedAccessException)
            {
                logs.Add(new LogInfo(name, null));
            }
            catch (EventLogException)
            {
                // a log that is switched off or has no file yet: nothing to list
            }
        }
        return logs;
    }
}
