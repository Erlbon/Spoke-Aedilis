namespace AdminTools.Engine.Services;

/// <summary>Running is every service that is not stopped, so a service that is starting or paused counts as running.</summary>
public enum StateGroup { All, Running, Stopped }

public static class ServiceFilter
{
    /// <summary>The services in the chosen state group whose name, display name or description holds the text (in any
    /// case), sorted by display name.</summary>
    public static IReadOnlyList<ServiceEntry> Apply(IEnumerable<ServiceEntry> services, string text, StateGroup group)
    {
        return services
            .Where(s => group == StateGroup.All || (group == StateGroup.Stopped) == s.IsStopped)
            .Where(s => Holds(s.Name, text) || Holds(s.DisplayName, text) || Holds(s.Description, text))
            .OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool Holds(string field, string text) => field.Contains(text, StringComparison.CurrentCultureIgnoreCase);
}
