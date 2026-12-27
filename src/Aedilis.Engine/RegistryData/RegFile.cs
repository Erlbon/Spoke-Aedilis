using System.Globalization;
using System.Text;

namespace Aedilis.Engine.RegistryData;

/// <summary>One value as the registry holds it: its name (empty for the default value), the type number and the bytes.</summary>
public sealed record RegValue(string Name, uint Type, byte[] Bytes)
{
    public const uint None = 0, String = 1, ExpandString = 2, Binary = 3, DWord = 4, MultiString = 7, QWord = 11;

    /// <summary>The types that this page can write back and put in a .reg file exactly. Any other type is left to Registry Editor.</summary>
    public bool Supported => Type switch
    {
        DWord => Bytes.Length == 4,
        QWord => Bytes.Length == 8,
        None or String or ExpandString or Binary or MultiString => true,
        _ => false,
    };

    public bool SameData(RegValue other) => Type == other.Type && Bytes.AsSpan().SequenceEqual(other.Bytes);
}

/// <summary>A change that a .reg file or the page asks for. <see cref="Key"/> is a path as the page holds it (HKEY_LOCAL_MACHINE\...).</summary>
public abstract record RegOp(string Key);

public sealed record CreateKey(string Key) : RegOp(Key);

/// <summary>Deletes the key and everything below it.</summary>
public sealed record DeleteKey(string Key) : RegOp(Key);

public sealed record SetValue(string Key, RegValue Value) : RegOp(Key);

public sealed record DeleteValue(string Key, string Name) : RegOp(Key);

/// <summary>Copies the key with everything below it to <see cref="To"/>, which must not exist (a key's rename is this and then a delete).</summary>
public sealed record CopyKey(string Key, string To) : RegOp(Key);

public sealed class RegFileException(int line, string message) : Exception($"Line {line}: {message}")
{
    public int Line { get; } = line;
}

/// <summary>Registry Editor's .reg files: written for a key's values, read into the changes they stand for.</summary>
public static class RegFile
{
    private const string Header = "Windows Registry Editor Version 5.00";

    /// <summary>The text of a .reg file for the keys given, each with its values. Save it as UTF-16 with a byte order mark.</summary>
    public static string Write(IEnumerable<(string Key, IReadOnlyList<RegValue> Values)> keys)
    {
        var text = new StringBuilder(Header).Append("\r\n");
        foreach (var (key, values) in keys)
        {
            text.Append("\r\n[").Append(key).Append("]\r\n");
            foreach (var value in values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
                text.Append(value.Name.Length == 0 ? "@" : "\"" + Escape(value.Name) + "\"").Append('=').Append(Data(value)).Append("\r\n");
        }
        return text.ToString();
    }

    public static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Data(RegValue v)
    {
        if (v.Type == RegValue.DWord && v.Bytes.Length == 4) return "dword:" + BitConverter.ToUInt32(v.Bytes).ToString("x8", CultureInfo.InvariantCulture);
        if (v.Type == RegValue.String && Quotable(v.Bytes)) return "\"" + Escape(Encoding.Unicode.GetString(v.Bytes, 0, v.Bytes.Length - 2)) + "\"";
        string bytes = string.Join(",", v.Bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        return v.Type == RegValue.Binary ? "hex:" + bytes : $"hex({v.Type:x}):" + bytes;
    }

    // a string is written as text only when it ends with its terminator and holds no other NUL and no line break that the file could not carry
    private static bool Quotable(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes.Length % 2 != 0 || bytes[^1] != 0 || bytes[^2] != 0) return false;
        string text = Encoding.Unicode.GetString(bytes, 0, bytes.Length - 2);
        return !text.Contains('\0') && !text.Contains('\r') && !text.Contains('\n');
    }

    /// <summary>The text of a .reg file as the bytes were saved: UTF-16 or UTF-8 with a byte order mark, otherwise Windows' older ANSI form
    /// (read as Latin-1, so that a character outside ASCII in a REGEDIT4 file is not read right).</summary>
    public static string Decode(byte[] file) => file switch
    {
        [0xFF, 0xFE, ..] => Encoding.Unicode.GetString(file, 2, file.Length - 2),
        [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode.GetString(file, 2, file.Length - 2),
        [0xEF, 0xBB, 0xBF, ..] => Encoding.UTF8.GetString(file, 3, file.Length - 3),
        _ => Encoding.Latin1.GetString(file),
    };

    /// <summary>The changes that the file stands for, in its order.</summary>
    /// <exception cref="RegFileException">The text is not a .reg file that this page can read, with the number of the line.</exception>
    public static IReadOnlyList<RegOp> Parse(string text)
    {
        var lines = Joined(text);
        var ops = new List<RegOp>();
        if (lines.Count == 0 || lines[0].Text is not (Header or "REGEDIT4")) throw new RegFileException(lines.Count == 0 ? 1 : lines[0].Number, "A .reg file starts with \"" + Header + "\".");
        string? key = null;
        bool ansi = lines[0].Text == "REGEDIT4";
        foreach (var (number, line) in lines.Skip(1))
        {
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']')) throw new RegFileException(number, "A key's line ends with ].");
                string name = line[1..^1];
                bool delete = name.StartsWith('-');
                var parts = (delete ? name[1..] : name).Split('\\');
                // not RegistryPath.Normalise: it trims the names, and a key's name may start or end with a space
                string hive = RegistryPath.Normalise(parts[0]) ?? throw new RegFileException(number, "The key does not start with a hive.");
                if (parts.Skip(1).Any(p => p.Length == 0)) throw new RegFileException(number, "A key's name is empty.");
                key = string.Join('\\', parts.Skip(1).Prepend(hive));
                if (parts.Length == 1 && delete) throw new RegFileException(number, "A hive cannot be deleted.");
                ops.Add(delete ? new DeleteKey(key) : new CreateKey(key));
                continue;
            }
            if (key == null) throw new RegFileException(number, "A value comes before any key.");
            ops.Add(ParseValue(number, line, key, ansi));
        }
        return ops;
    }

    // the lines of the file, comments and blank lines left out, a line that ends in a backslash joined with the next
    private static List<(int Number, string Text)> Joined(string text)
    {
        var lines = new List<(int, string)>();
        string? open = null;
        int start = 0, n = 0;
        foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            n++;
            string line = open == null ? raw.Trim() : raw.TrimStart();
            if (open == null && (line.Length == 0 || line.StartsWith(';'))) continue;
            if (open == null) start = n;
            string joined = open + line;
            if (line.EndsWith('\\') && IsHex(joined)) open = joined[..^1];
            else
            {
                lines.Add((start, joined));
                open = null;
            }
        }
        if (open != null) lines.Add((start, open));
        return lines;
    }

    private static bool IsHex(string line)
    {
        int at = line.IndexOf('=');
        return at > 0 && line[(at + 1)..].StartsWith("hex", StringComparison.Ordinal);
    }

    private static RegOp ParseValue(int number, string line, string key, bool ansi)
    {
        string name;
        int at;
        if (line.StartsWith('@')) { name = ""; at = 1; }
        else if (line.StartsWith('"'))
        {
            var sb = new StringBuilder();
            at = 1;
            for (; at < line.Length && line[at] != '"'; at++)
            {
                if (line[at] == '\\' && at + 1 < line.Length) at++;
                sb.Append(line[at]);
            }
            if (at >= line.Length) throw new RegFileException(number, "The value's name has no closing quote.");
            name = sb.ToString();
            at++;
        }
        else throw new RegFileException(number, "A value's line starts with a name in quotes or with @.");
        if (at >= line.Length || line[at] != '=') throw new RegFileException(number, "The value's name is not followed by =.");
        string data = line[(at + 1)..].Trim();
        if (data == "-") return new DeleteValue(key, name);
        uint type = TypeOf(number, data, out var bytes);
        // in a REGEDIT4 file the text types are bytes of ANSI, which Windows keeps as UTF-16
        if (ansi && type is RegValue.String or RegValue.ExpandString or RegValue.MultiString && data.StartsWith("hex", StringComparison.Ordinal))
            bytes = Encoding.Unicode.GetBytes(Encoding.Latin1.GetString(bytes));
        var value = new RegValue(name, type, bytes);
        if ((type == RegValue.DWord && bytes.Length != 4) || (type == RegValue.QWord && bytes.Length != 8))
            throw new RegFileException(number, "A dword holds four bytes and a qword eight.");
        return new SetValue(key, value);
    }

    private static uint TypeOf(int number, string data, out byte[] bytes)
    {
        if (data.StartsWith('"'))
        {
            var sb = new StringBuilder();
            int i = 1;
            for (; i < data.Length && data[i] != '"'; i++)
            {
                if (data[i] == '\\' && i + 1 < data.Length) i++;
                sb.Append(data[i]);
            }
            if (i >= data.Length) throw new RegFileException(number, "A text value ends with a quote.");
            if (data[(i + 1)..].TrimStart() is { Length: > 0 } rest && rest[0] != ';') throw new RegFileException(number, "Only a comment can follow a text value.");
            bytes = Encoding.Unicode.GetBytes(sb + "\0");
            return RegValue.String;
        }
        if (data.StartsWith("dword:", StringComparison.Ordinal))
        {
            if (!uint.TryParse(data[6..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint number32) || data.Length != 14)
                throw new RegFileException(number, "A dword is eight hexadecimal digits.");
            bytes = BitConverter.GetBytes(number32);
            return RegValue.DWord;
        }
        if (data.StartsWith("hex", StringComparison.Ordinal) && data.IndexOf(':') is var colon and > 2)
        {
            string type = data[3..colon];
            uint kind = RegValue.Binary;
            if (type.Length > 0 && !(type.StartsWith('(') && type.EndsWith(')') && uint.TryParse(type[1..^1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out kind)))
                throw new RegFileException(number, "A hex value's type is written hex(N).");
            string list = data[(colon + 1)..].Trim();
            var parts = list.Length == 0 ? [] : list.Split(',', StringSplitOptions.TrimEntries);
            bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length is 0 or > 2 || !byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
                    throw new RegFileException(number, "A hex value is bytes of two hexadecimal digits separated by commas.");
            return kind;
        }
        throw new RegFileException(number, "The value is not text, dword or hex.");
    }
}
