namespace Aedilis.Engine.RegistryData;

/// <summary>A key's path as the Registry page holds it: a hive and the keys below it, such as <c>HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft</c>.
/// The empty path is the list of the hives.</summary>
public static class RegistryPath
{
    public static readonly IReadOnlyList<string> Hives =
        ["HKEY_CLASSES_ROOT", "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE", "HKEY_USERS", "HKEY_CURRENT_CONFIG"];

    private static readonly string[] Short = ["HKCR", "HKCU", "HKLM", "HKU", "HKCC"];

    /// <summary>What Registry Editor puts before a path when it copies one.</summary>
    public const string ComputerPrefix = @"Computer\";

    /// <summary>The path in the form the page uses, or null when it does not start with a hive. Accepts what Registry Editor's address
    /// bar shows (with <c>Computer\</c> before it), the short names (HKLM, HKCU, HKCR, HKU, HKCC), any case, and a backslash at the end.</summary>
    public static string? Normalise(string? text)
    {
        var parts = (text ?? "").Split('\\', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 0 && parts[0].Equals("Computer", StringComparison.OrdinalIgnoreCase)) parts.RemoveAt(0);
        if (parts.Count == 0) return null;
        int hive = IndexOfHive(parts[0]);
        if (hive < 0) return null;
        parts[0] = Hives[hive];
        return string.Join('\\', parts);
    }

    public static string NameOf(string path) => path[(path.LastIndexOf('\\') + 1)..];

    public static string Child(string path, string name) => path.Length == 0 ? name : path + @"\" + name;

    /// <summary>The path as Registry Editor copies it.</summary>
    public static string Display(string path) => ComputerPrefix + path;

    private static int IndexOfHive(string name)
    {
        for (int i = 0; i < Hives.Count; i++)
            if (name.Equals(Hives[i], StringComparison.OrdinalIgnoreCase) || name.Equals(Short[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
