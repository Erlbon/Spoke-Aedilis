namespace Aedilis.Engine;

internal static class Csv
{
    /// <summary>One line of CSV. A field starting with a character a spreadsheet reads as a formula (= + - @ or a tab)
    /// gets a leading apostrophe, so opening the file never runs anything from it. A field that holds a comma, a quote
    /// or a line break is put in quotes, with each quote doubled.</summary>
    public static string Line(params string[] fields) => string.Join(",", fields.Select(Field)) + "\r\n";

    private static string Field(string text)
    {
        if (text.Length > 0 && "=+-@\t".IndexOf(text[0]) >= 0) text = "'" + text;
        return text.IndexOfAny([',', '"', '\r', '\n']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
