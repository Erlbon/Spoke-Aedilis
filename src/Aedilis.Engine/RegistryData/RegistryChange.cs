using Aedilis.Engine.Rights;

namespace Aedilis.Engine.RegistryData;

/// <summary>The registry as it is now, exactly (values as bytes), for counting what a change touches and for the backup of it.</summary>
public interface IRegistryExact : IRegistryView
{
    bool KeyExists(string path);

    /// <summary>Whether this program may read the key (a key that is not there counts as readable).</summary>
    bool Readable(string path);

    /// <summary>Whether the key is a link: what is read or deleted through it is the key it points to.</summary>
    bool IsLink(string path);

    /// <summary>The owner and the permissions of a key, or null when Windows keeps them closed to this program.</summary>
    KeyPermissions? PermissionsOf(string path);

    /// <summary>The values of a key; the default value has the empty name.</summary>
    IReadOnlyList<RegValue> ValuesOf(string path);

    IReadOnlyList<string> SubKeys(string path);
}

/// <summary>One line of a key's permissions: who, allowed or denied, which rights, and whether the key got it from the one above.</summary>
public sealed record PermissionRule(string Who, bool Allow, string Rights, bool Inherited);

public sealed record KeyPermissions(string Owner, IReadOnlyList<PermissionRule> Rules);

public enum PlanProblem
{
    None,
    /// <summary>More keys and values than <see cref="RegistryChange.MostItems"/> go or come.</summary>
    TooBig,
    /// <summary>A value of a type that the page cannot put back exactly.</summary>
    UnsupportedType,
    /// <summary>A key or value name with a control character in it, which the text for the script cannot carry.</summary>
    UnsupportedName,
    /// <summary>A key of <see cref="RegistryChange.Protected"/>: deleting or copying it is left to Registry Editor.</summary>
    ProtectedKey,
    /// <summary>A key to delete or copy is a link, or holds one: the key it points to, somewhere else, would be emptied.</summary>
    Link,
    /// <summary>A change in HKEY_CLASSES_ROOT: it is a mix of the PC's keys and the keys of the account that looks, which with rights may be another one.</summary>
    ClassesRoot,
    /// <summary>A key that Windows keeps closed to this program: what is in it cannot be counted or copied first.</summary>
    Unreadable,
    /// <summary>One change in HKEY_CURRENT_USER and others elsewhere: the whole script would run with rights, and Windows may run it as another account.</summary>
    MixedHome,
}

/// <summary>What a list of changes would do to the registry as it is now. <see cref="Hives"/> are the hives that it touches.</summary>
public sealed record RegPlan(IReadOnlyList<RegOp> Ops, int Adds, int Changes, int Deletes, IReadOnlyList<string> Hives, PlanProblem Problem);

/// <summary>Counting, backing up and handing on the changes that the Registry page makes (cards 4298B, 4299A, 4300A).</summary>
public static class RegistryChange
{
    /// <summary>The most keys and values that one change may delete, copy or back up: more is refused and left to Registry Editor.</summary>
    public const int MostItems = 5000;

    private const string Home = "HKEY_CURRENT_USER";

    /// <summary>Every key of the change is in the user's own part of the registry, so that no rights are asked for.</summary>
    public static bool NeedsRights(IEnumerable<RegOp> ops) =>
        ops.Any(o => !InHome(o.Key) || (o is CopyKey c && !InHome(c.To)));

    private static bool InHome(string key) => HiveOf(key).Equals(Home, StringComparison.OrdinalIgnoreCase);

    private static string HiveOf(string key) => key.Split('\\')[0];

    /// <summary>A key that is never deleted or renamed here: a hive, a key right below one, and a key right below
    /// HKEY_LOCAL_MACHINE\SYSTEM (Select, Setup), which Windows needs to start.</summary>
    public static bool Protected(string key) =>
        key.Count(c => c == '\\') is var depth && (depth < 2 || (depth == 2 && key.StartsWith(@"HKEY_LOCAL_MACHINE\SYSTEM\", StringComparison.OrdinalIgnoreCase)));

    public static RegPlan Plan(IReadOnlyList<RegOp> ops, IRegistryExact now)
    {
        var values = new Dictionary<string, IReadOnlyList<RegValue>>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<RegValue> Of(string key) => values.TryGetValue(key, out var v) ? v : values[key] = now.ValuesOf(key);
        var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int adds = 0, changes = 0, deletes = 0, items = 0;
        var problem = PlanProblem.None;
        void Refuse(PlanProblem why)
        {
            if (problem == PlanProblem.None) problem = why;
        }

        if (ops.Any(o => HiveOf(o.Key).Equals("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase))) Refuse(PlanProblem.ClassesRoot);

        // a key that Windows keeps closed to this program cannot be counted or copied first: the change is left to Registry Editor
        bool Counted(string key, out int keys, out int vals)
        {
            keys = vals = 0;
            var open = new Stack<string>([key]);
            while (open.Count > 0)
            {
                string at = open.Pop();
                keys++;
                if (now.IsLink(at))
                {
                    Refuse(PlanProblem.Link);
                    continue;
                }
                if (!now.Readable(at)) Refuse(PlanProblem.Unreadable);
                var held = now.ValuesOf(at);
                vals += held.Count;
                if (held.Any(v => !v.Supported)) Refuse(PlanProblem.UnsupportedType);
                if (keys + vals > MostItems) return false;
                foreach (string sub in now.SubKeys(at)) open.Push(RegistryPath.Child(at, sub));
            }
            return true;
        }

        foreach (var op in ops)
        {
            if (Names(op).Any(HasControl)) Refuse(PlanProblem.UnsupportedName);
            switch (op)
            {
                case CreateKey c:
                    if (!now.KeyExists(c.Key) && made.Add(c.Key)) adds++;
                    break;
                case SetValue s:
                    if (!s.Value.Supported) Refuse(PlanProblem.UnsupportedType);
                    if (!now.KeyExists(s.Key))
                    {
                        if (made.Add(s.Key)) adds++;
                        adds++;
                        break;
                    }
                    if (!now.Readable(s.Key)) Refuse(PlanProblem.Unreadable);
                    if (Of(s.Key).FirstOrDefault(v => v.Name.Equals(s.Value.Name, StringComparison.OrdinalIgnoreCase)) is not { } old) adds++;
                    else
                    {
                        if (!old.Supported) Refuse(PlanProblem.UnsupportedType);   // what is written over must go in the copy exactly
                        if (!old.SameData(s.Value)) changes++;
                    }
                    break;
                case DeleteValue d:
                    if (!now.KeyExists(d.Key)) break;
                    if (!now.Readable(d.Key)) Refuse(PlanProblem.Unreadable);
                    if (Of(d.Key).FirstOrDefault(v => v.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) is { } gone)
                    {
                        if (!gone.Supported) Refuse(PlanProblem.UnsupportedType);
                        deletes++;
                    }
                    break;
                case DeleteKey k:
                    if (Protected(k.Key)) Refuse(PlanProblem.ProtectedKey);
                    if (now.KeyExists(k.Key))
                    {
                        if (!Counted(k.Key, out int keys, out int vals)) Refuse(PlanProblem.TooBig);
                        deletes += keys + vals;
                        items += keys + vals;
                    }
                    break;
                case CopyKey p:
                    if (Protected(p.Key) || Protected(p.To)) Refuse(PlanProblem.ProtectedKey);
                    if (now.KeyExists(p.Key))
                    {
                        if (!Counted(p.Key, out int keys, out int vals)) Refuse(PlanProblem.TooBig);
                        adds += keys + vals;
                    }
                    break;
            }
            if (items > MostItems) Refuse(PlanProblem.TooBig);
        }
        // Windows' question may be answered with another account's: its HKEY_CURRENT_USER is not the one that was counted and copied
        if (NeedsRights(ops) && ops.Any(o => InHome(o.Key))) Refuse(PlanProblem.MixedHome);
        var hives = ops.SelectMany(o => o is CopyKey c ? new[] { o.Key, c.To } : [o.Key]).Select(HiveOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new RegPlan(ops, adds, changes, deletes, hives, problem);
    }

    /// <summary>The .reg text that puts back what the changes would write over or delete: the values they set or delete, as they are now,
    /// and every key they delete with all that is below it. None when the changes only add.</summary>
    public static string? Backup(IReadOnlyList<RegOp> ops, IRegistryExact now)
    {
        var keep = new SortedDictionary<string, Dictionary<string, RegValue>>(StringComparer.OrdinalIgnoreCase);
        void Keep(string key, RegValue value)
        {
            if (!keep.TryGetValue(key, out var held)) keep[key] = held = new(StringComparer.OrdinalIgnoreCase);
            held[value.Name] = value;
        }
        void KeepKey(string key)
        {
            if (!keep.ContainsKey(key)) keep[key] = new(StringComparer.OrdinalIgnoreCase);
        }
        foreach (var op in ops)
        {
            switch (op)
            {
                case SetValue s when now.KeyExists(s.Key):
                    foreach (var v in now.ValuesOf(s.Key).Where(v => v.Name.Equals(s.Value.Name, StringComparison.OrdinalIgnoreCase))) Keep(s.Key, v);
                    break;
                case DeleteValue d when now.KeyExists(d.Key):
                    foreach (var v in now.ValuesOf(d.Key).Where(v => v.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase))) Keep(d.Key, v);
                    break;
                case DeleteKey k when now.KeyExists(k.Key):
                    var open = new Stack<string>([k.Key]);
                    while (open.Count > 0)
                    {
                        string at = open.Pop();
                        KeepKey(at);
                        foreach (var v in now.ValuesOf(at)) Keep(at, v);
                        foreach (string sub in now.SubKeys(at)) open.Push(RegistryPath.Child(at, sub));
                    }
                    break;
            }
        }
        return keep.Count == 0 ? null : RegFile.Write(keep.Select(k => (k.Key, (IReadOnlyList<RegValue>)k.Value.Values.ToList())));
    }

    /// <summary>Whether this program can itself put back a copy that <see cref="Backup"/> made: a big one does not fit in one question to
    /// Windows, and a name with a control character does not get through.</summary>
    public static bool CanImport(string copy)
    {
        try
        {
            RightsScripts.CommandLine(RightsScripts.ChangeRegistry(ScriptText(RegFile.Parse(copy))));
            return true;
        }
        catch (Exception e) when (e is RightsTooBigException or RegFileException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The .reg text of a key with everything below it, or null with the reason: more than <see cref="MostItems"/> keys and
    /// values, a key closed to this program, or a value that cannot be written exactly (a file that left them out would look whole).</summary>
    public static string? Export(string key, IRegistryExact now, out PlanProblem problem)
    {
        problem = PlanProblem.None;
        var keys = new List<(string Key, IReadOnlyList<RegValue> Values)>();
        var open = new Stack<string>([key]);
        int items = 0;
        while (open.Count > 0)
        {
            string at = open.Pop();
            var values = now.ValuesOf(at);
            keys.Add((at, values));
            items += 1 + values.Count;
            if (!now.Readable(at)) problem = PlanProblem.Unreadable;
            else if (values.Any(v => !v.Supported)) problem = PlanProblem.UnsupportedType;
            else if (items > MostItems) problem = PlanProblem.TooBig;
            if (problem != PlanProblem.None) return null;
            foreach (string sub in now.SubKeys(at).OrderByDescending(s => s, StringComparer.OrdinalIgnoreCase)) open.Push(RegistryPath.Child(at, sub));
        }
        return RegFile.Write(keys);
    }

    /// <summary>Whether a key's path or a value's name holds a character that the text for the script uses to tell its parts apart (any
    /// control character); such a name is left to Registry Editor.</summary>
    public static bool HasControl(string text) => text.Any(char.IsControl);

    private static IEnumerable<string> Names(RegOp op) => op switch
    {
        SetValue s => [s.Key, s.Value.Name],
        DeleteValue d => [d.Key, d.Name],
        CopyKey c => [c.Key, c.To],
        _ => [op.Key],
    };

    /// <summary>The changes as the text that the registry script reads: a line for each, its letter (C make key, K delete key, S set
    /// value, V delete value, P copy key), the hive, the key below it, the value's name or the key to copy to, the type number
    /// (<c>-1</c> for REG_NONE, as .NET has it) and the bytes in base64, the parts told apart by U+0001. Everything is compressed as
    /// one, so names go as they are; one that holds a control character is refused.</summary>
    /// <exception cref="ArgumentException">A name holds a control character, or a key is copied to another hive.</exception>
    public static string ScriptText(IReadOnlyList<RegOp> ops)
    {
        if (ops.SelectMany(Names).Any(HasControl)) throw new ArgumentException("A name holds a control character.", nameof(ops));
        string Hive(string key) => HiveOf(key).ToUpperInvariant() switch
        {
            "HKEY_CLASSES_ROOT" => "ClassesRoot",
            "HKEY_CURRENT_USER" => "CurrentUser",
            "HKEY_LOCAL_MACHINE" => "LocalMachine",
            "HKEY_USERS" => "Users",
            _ => "CurrentConfig",
        };
        string Under(string key) => key.Contains('\\') ? key[(key.IndexOf('\\') + 1)..] : "";
        string Line(char letter, string key, string name, uint type, byte[] bytes) =>
            string.Join('\u0001', letter, Hive(key), Under(key), name, type == RegValue.None ? -1 : (int)type, Convert.ToBase64String(bytes));
        var lines = ops.Select(op => op switch
        {
            CreateKey c => Line('C', c.Key, "", 0, []),
            DeleteKey k => Line('K', k.Key, "", 0, []),
            SetValue s => Line('S', s.Key, s.Value.Name, s.Value.Type, s.Value.Bytes),
            DeleteValue d => Line('V', d.Key, d.Name, 0, []),
            CopyKey p => Hive(p.Key) == Hive(p.To) ? Line('P', p.Key, Under(p.To), 0, []) : throw new ArgumentException("A key is copied within its hive."),
            _ => throw new ArgumentException("Unknown change."),
        });
        return string.Join("\n", lines);
    }
}
