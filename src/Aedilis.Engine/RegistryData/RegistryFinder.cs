using Microsoft.Win32;

namespace Aedilis.Engine.RegistryData;

public enum HitKind { KeyName, ValueName, ValueData }

/// <summary>A match: the key it is in, what matched, and for a value the value's name and data.</summary>
public sealed record RegistryHit(string Key, HitKind Kind, string ValueName = "", string Data = "");

public enum FindEnd { Finished, Stopped, TooMany }

/// <summary>Which parts of the registry a search looks at, as Registry Editor's Find does.</summary>
public sealed record FindWhere(bool KeyNames = true, bool ValueNames = true, bool ValueData = true);

public static class RegistryFinder
{
    public const int MostHits = 1000;

    /// <summary>Looks for <paramref name="text"/> (in any case) in the keys below each start, one key at a time, and reports each match
    /// and each key it visits as it goes. Binary data is not searched. It stops when told to and after <see cref="MostHits"/> matches.</summary>
    public static FindEnd Find(IRegistryView view, IEnumerable<string> starts, string text, FindWhere where, Action<RegistryHit> found, Action<string> visiting,
        CancellationToken stop)
    {
        int hits = 0;
        bool Report(RegistryHit hit)
        {
            found(hit);
            return ++hits >= MostHits;
        }

        var todo = new Stack<string>(starts.Reverse());
        while (todo.Count > 0)
        {
            if (stop.IsCancellationRequested) return FindEnd.Stopped;
            string path = todo.Pop();
            visiting(path);
            if (where.KeyNames && path.Contains('\\') && Holds(RegistryPath.NameOf(path), text) && Report(new RegistryHit(path, HitKind.KeyName))) return FindEnd.TooMany;
            if (where.ValueNames || where.ValueData)
            {
                foreach (var value in view.Values(path).Values)
                {
                    if (where.ValueNames && !value.NotSet && Holds(value.Name, text) && Report(new RegistryHit(path, HitKind.ValueName, value.Name, value.Data))) return FindEnd.TooMany;
                    if (where.ValueData && value.Kind != RegistryValueKind.Binary && Holds(value.Data, text)
                        && Report(new RegistryHit(path, HitKind.ValueData, value.Name, value.Data))) return FindEnd.TooMany;
                }
            }
            foreach (var child in view.Children(path).Reverse())
                if (!IsLink(path, child.Name)) todo.Push(RegistryPath.Child(path, child.Name));
        }
        return FindEnd.Finished;
    }

    private static bool Holds(string field, string text) => field.Contains(text, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>CurrentControlSet is a link to one of the ControlSets, which the search visits anyway.</summary>
    private static bool IsLink(string path, string child) =>
        path.Equals(@"HKEY_LOCAL_MACHINE\SYSTEM", StringComparison.OrdinalIgnoreCase) && child.Equals("CurrentControlSet", StringComparison.OrdinalIgnoreCase);
}
