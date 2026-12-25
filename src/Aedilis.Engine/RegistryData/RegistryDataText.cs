using System.Globalization;
using System.Text;

namespace Aedilis.Engine.RegistryData;

/// <summary>A value's data as the edit form shows and reads it: text for the two string types, a number (decimal, or 0x and hexadecimal)
/// for dword and qword, one string for each line for a list of strings, hexadecimal bytes for binary.</summary>
public static class RegistryDataText
{
    /// <summary>The types the form offers, in the order of its list.</summary>
    public static readonly IReadOnlyList<uint> Types = [RegValue.String, RegValue.ExpandString, RegValue.DWord, RegValue.QWord, RegValue.MultiString, RegValue.Binary];

    public static string TypeName(uint type) => type switch
    {
        RegValue.String => "REG_SZ",
        RegValue.ExpandString => "REG_EXPAND_SZ",
        RegValue.Binary => "REG_BINARY",
        RegValue.DWord => "REG_DWORD",
        RegValue.MultiString => "REG_MULTI_SZ",
        RegValue.QWord => "REG_QWORD",
        RegValue.None => "REG_NONE",
        _ => "REG_" + type,
    };

    /// <summary>The bytes for the text, or null when the text is not data of that type.</summary>
    public static byte[]? Parse(uint type, string text)
    {
        switch (type)
        {
            case RegValue.String:
            case RegValue.ExpandString:
                return text.Contains('\0') ? null : Encoding.Unicode.GetBytes(text + "\0");
            case RegValue.MultiString:
                var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
                return lines.Any(l => l.Contains('\0')) ? null : Encoding.Unicode.GetBytes(string.Concat(lines.Select(l => l + "\0")) + "\0");
            case RegValue.DWord:
                return Number(text, uint.MaxValue) is { } d ? BitConverter.GetBytes((uint)d) : null;
            case RegValue.QWord:
                return Number(text, ulong.MaxValue) is { } q ? BitConverter.GetBytes(q) : null;
            case RegValue.Binary:
                var parts = text.Split([' ', ',', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
                var bytes = new byte[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    if (parts[i].Length > 2 || !byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i])) return null;
                return bytes;
            default:
                return null;
        }
    }

    /// <summary>The text for the bytes, such that <see cref="Parse"/> gives the same bytes back; null when the bytes are not of the type's shape.</summary>
    public static string? Format(uint type, byte[] bytes)
    {
        switch (type)
        {
            case RegValue.String:
            case RegValue.ExpandString:
                return Strings(bytes) is { Count: 1 } one ? one[0] : null;
            case RegValue.MultiString:
                if (Strings(bytes) is not { } many) return null;
                return many is [""] ? "" : many.All(l => l.Length > 0) ? string.Join(Environment.NewLine, many) : null;
            case RegValue.DWord:
                return bytes.Length == 4 ? BitConverter.ToUInt32(bytes).ToString(CultureInfo.InvariantCulture) : null;
            case RegValue.QWord:
                return bytes.Length == 8 ? BitConverter.ToUInt64(bytes).ToString(CultureInfo.InvariantCulture) : null;
            case RegValue.Binary:
                return string.Join(" ", bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
            default:
                return null;
        }
    }

    private static ulong? Number(string text, ulong most)
    {
        text = text.Trim();
        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return ulong.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out ulong n) && n <= most ? n : null;
    }

    // the strings of a value as Windows stores them: each ends with a NUL (a list ends with one more); a value that does not is not read here
    private static List<string>? Strings(byte[] bytes)
    {
        if (bytes.Length % 2 != 0) return null;
        string all = Encoding.Unicode.GetString(bytes);
        if (all.Length == 0) return [""];
        if (!all.EndsWith('\0')) return null;
        var parts = all[..^1].Split('\0').ToList();
        if (parts.Count > 1 && parts[^1].Length == 0) parts.RemoveAt(parts.Count - 1);
        return parts;
    }
}
