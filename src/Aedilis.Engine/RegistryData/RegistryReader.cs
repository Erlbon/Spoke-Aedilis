using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Aedilis.Engine.RegistryData;

/// <summary>One key below another. <see cref="HasChildren"/> tells whether the tree should offer to open it.</summary>
public sealed record RegistryChild(string Name, bool HasChildren);

/// <summary>One value of a key as the page shows it. <see cref="Data"/> is text: numbers as hexadecimal and decimal, a list of strings
/// separated by spaces, binary as hexadecimal bytes (the first 4096; a longer value ends in an ellipsis). <see cref="NotSet"/> is the
/// (Default) value of a key that has none.</summary>
public sealed record RegistryValueEntry(string Name, RegistryValueKind Kind, string Data, bool NotSet = false)
{
    public const string DefaultName = "";

    /// <summary>The name in Registry Editor's type column: REG_SZ and the others.</summary>
    public string TypeName => Kind switch
    {
        RegistryValueKind.String => "REG_SZ",
        RegistryValueKind.ExpandString => "REG_EXPAND_SZ",
        RegistryValueKind.Binary => "REG_BINARY",
        RegistryValueKind.DWord => "REG_DWORD",
        RegistryValueKind.MultiString => "REG_MULTI_SZ",
        RegistryValueKind.QWord => "REG_QWORD",
        RegistryValueKind.None => "REG_NONE",
        _ => "REG_" + (int)Kind,
    };
}

/// <summary>The values of a key, or that Windows keeps the key closed to this program (<see cref="Refused"/>; Windows allows only the
/// system, or only an administrator, to read some keys).</summary>
public sealed record ValuesRead(IReadOnlyList<RegistryValueEntry> Values, bool Refused = false);

/// <summary>Where the page reads the registry from: Windows' own, or made-up data in a test.</summary>
public interface IRegistryView
{
    /// <summary>The keys directly below <paramref name="path"/>, by name; the hives for the empty path. A key that is closed to this program has none.</summary>
    IReadOnlyList<RegistryChild> Children(string path);

    ValuesRead Values(string path);
}

/// <summary>Reads the registry through <see cref="RegistryKey"/> with read access only. It needs no administrator rights and can change nothing.</summary>
public sealed class RegistryReader : IRegistryExact
{
    private const int MostBytesShown = 4096;

    public KeyPermissions? PermissionsOf(string path)
    {
        try
        {
            using var key = Open(path);
            if (key == null) return null;
            var security = key.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            string Name(IdentityReference id)
            {
                try { return id.Translate(typeof(NTAccount)).Value; }
                catch (SystemException) { return id.Value; }   // no account of that name, or a domain that does not answer
            }
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<RegistryAccessRule>()
                .Select(r => new PermissionRule(Name(r.IdentityReference), r.AccessControlType == AccessControlType.Allow, r.RegistryRights.ToString(), r.IsInherited)).ToList();
            return new KeyPermissions(security.GetOwner(typeof(SecurityIdentifier)) is { } owner ? Name(owner) : "", rules);
        }
        catch (SystemException)
        {
            return null;
        }
    }

    public bool KeyExists(string path)
    {
        try
        {
            using var key = Open(path);
            return key != null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;   // it is there, closed to this program
        }
        catch (ArgumentException)
        {
            return false;   // a name Windows takes for no key (too long)
        }
    }

    public bool Readable(string path)
    {
        try
        {
            using var key = Open(path);
            return true;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            return true;   // not there
        }
    }

    // .NET's own registry class always goes on to the key that a link points to
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(SafeRegistryHandle key, string name, int options, int access, out SafeRegistryHandle opened);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, IntPtr reserved, out int type, IntPtr data, IntPtr size);

    public bool IsLink(string path)
    {
        const int openLink = 8, queryValue = 1, link = 6;   // REG_OPTION_OPEN_LINK, KEY_QUERY_VALUE, REG_LINK
        int cut = path.IndexOf('\\');
        if (cut < 0) return false;
        using var hive = Hive(path[..cut]);
        if (RegOpenKeyExW(hive.Handle, path[(cut + 1)..], openLink, queryValue, out var key) != 0) return false;   // not there, or closed: Readable says so
        using (key) return RegQueryValueExW(key, "SymbolicLinkValue", IntPtr.Zero, out int type, IntPtr.Zero, IntPtr.Zero) == 0 && type == link;
    }

    public IReadOnlyList<RegValue> ValuesOf(string path)
    {
        try
        {
            using var key = Open(path);
            return key?.GetValueNames().Select(name => Exact(key, name)).ToList() ?? [];
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    public IReadOnlyList<string> SubKeys(string path) => Children(path).Select(c => c.Name).ToList();

    private static RegValue Exact(RegistryKey key, string name)
    {
        object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        uint type = key.GetValueKind(name) switch
        {
            RegistryValueKind.None => RegValue.None,
            RegistryValueKind.Unknown => uint.MaxValue,
            var kind => (uint)(int)kind,
        };
        byte[] bytes = value switch
        {
            string text => Encoding.Unicode.GetBytes(text + "\0"),
            string[] lines => Encoding.Unicode.GetBytes(string.Concat(lines.Select(l => l + "\0")) + "\0"),
            int number => BitConverter.GetBytes(number),
            long number => BitConverter.GetBytes(number),
            byte[] raw => raw,
            _ => [],
        };
        return new RegValue(name, type, bytes);
    }

    public IReadOnlyList<RegistryChild> Children(string path)
    {
        if (path.Length == 0) return RegistryPath.Hives.Select(h => new RegistryChild(h, true)).ToList();
        try
        {
            using var key = Open(path);
            if (key == null) return [];
            return key.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(name => new RegistryChild(name, HasChildren(key, name))).ToList();
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    public ValuesRead Values(string path)
    {
        try
        {
            using var key = Open(path);
            if (key == null) return new ValuesRead([]);
            var values = key.GetValueNames().Select(name => Read(key, name)).ToList();
            if (!values.Any(v => v.Name == RegistryValueEntry.DefaultName)) values.Add(new RegistryValueEntry(RegistryValueEntry.DefaultName, RegistryValueKind.String, "", NotSet: true));
            return new ValuesRead(values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            return new ValuesRead([], true);
        }
        catch (IOException)   // the key was deleted between listing and reading
        {
            return new ValuesRead([]);
        }
    }

    private static bool HasChildren(RegistryKey parent, string name)
    {
        try
        {
            using var child = parent.OpenSubKey(name, false);
            return child?.SubKeyCount > 0;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;   // closed to this program: the page says so when the key is picked
        }
    }

    private static RegistryKey? Open(string path)
    {
        int cut = path.IndexOf('\\');
        var root = Hive(cut < 0 ? path : path[..cut]);
        return cut < 0 ? root : root.OpenSubKey(path[(cut + 1)..], false);
    }

    private static RegistryKey Hive(string name) => RegistryKey.OpenBaseKey(name switch
    {
        "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
        "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
        "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
        "HKEY_USERS" => RegistryHive.Users,
        _ => RegistryHive.CurrentConfig,
    }, RegistryView.Default);

    private static RegistryValueEntry Read(RegistryKey key, string name)
    {
        var kind = key.GetValueKind(name);
        object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new RegistryValueEntry(name, kind, value switch
        {
            string text => text,
            int number => $"0x{number:x8} ({(uint)number})",
            long number => $"0x{number:x16} ({(ulong)number})",
            string[] lines => string.Join(" ", lines),
            byte[] bytes => Hex(bytes),
            _ => "",
        });
    }

    private static string Hex(byte[] bytes)
    {
        string shown = string.Join(" ", bytes.Take(MostBytesShown).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        return bytes.Length > MostBytesShown ? shown + " …" : shown;
    }
}
