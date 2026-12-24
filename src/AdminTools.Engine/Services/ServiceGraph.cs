namespace AdminTools.Engine.Services;

/// <summary>Who needs whom among the services, for the question before a service that others need is stopped.</summary>
public sealed class ServiceGraph
{
    private readonly Dictionary<string, List<ServiceEntry>> _neededBy = new(StringComparer.OrdinalIgnoreCase);

    public ServiceGraph(IEnumerable<ServiceEntry> services)
    {
        foreach (var service in services)
        {
            foreach (string needed in service.DependsOn)
            {
                if (!_neededBy.TryGetValue(needed, out var list)) _neededBy[needed] = list = new List<ServiceEntry>();
                list.Add(service);
            }
        }
    }

    /// <summary>The services that are not stopped and need this one, directly or through others, in an order they can be
    /// stopped in: each comes before the services it needs.</summary>
    public IReadOnlyList<ServiceEntry> ToStopFirst(string name)
    {
        var order = new List<ServiceEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
        Visit(name);
        return order;

        void Visit(string current)
        {
            if (!_neededBy.TryGetValue(current, out var dependents)) return;
            foreach (var dependent in dependents)
            {
                if (dependent.IsStopped || !seen.Add(dependent.Name)) continue;
                Visit(dependent.Name);
                order.Add(dependent);
            }
        }
    }
}
